package main

import (
	"bufio"
	"encoding/binary"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/netip"
	"os"
	"path/filepath"
	"runtime"
	"sync"
)

// All profiles on a device share this append-only namespace. Never recycle an
// address: cached DNS from another profile/session must not identify a new site.
type domainLeases struct {
	mu     sync.Mutex
	file   *os.File
	offset int64
	names  map[string]uint32
	slots  map[uint32]string
	next   uint32
}
type domainLease struct {
	Name string `json:"name"`
	Slot uint32 `json:"slot"`
}

func openDomainLeases(path string) (*domainLeases, error) {
	if path == "" {
		root, e := os.UserCacheDir()
		if e != nil {
			return nil, e
		}
		folder := "Routeweave"
		if runtime.GOOS == "linux" {
			root, e = os.UserConfigDir()
			if e != nil {
				return nil, e
			}
			folder = "routeweave"
		}
		path = filepath.Join(root, folder, "domain-leases-v1.jsonl")
	}
	if !filepath.IsAbs(path) {
		return nil, errors.New("domain lease file must be an absolute private data path")
	}
	if e := os.MkdirAll(filepath.Dir(path), 0700); e != nil {
		return nil, e
	}
	f, e := os.OpenFile(path, os.O_CREATE|os.O_RDWR, 0600)
	if e != nil {
		return nil, e
	}
	l := &domainLeases{file: f, names: map[string]uint32{}, slots: map[uint32]string{}, next: 2}
	unlock, e := lockDomainJournal(f)
	if e == nil {
		e = l.refresh()
		unlock()
	}
	if e != nil {
		f.Close()
		return nil, fmt.Errorf("domain DNS lease journal: %w", e)
	}
	return l, nil
}
func (l *domainLeases) close() { l.file.Close() }
func (l *domainLeases) refresh() error {
	if _, e := l.file.Seek(l.offset, 0); e != nil {
		return e
	}
	reader := bufio.NewReader(l.file)
	for {
		line, e := reader.ReadBytes('\n')
		if e == io.EOF && len(line) == 0 {
			return nil
		}
		if e != nil {
			return errors.New("incomplete lease journal; refusing to reuse cached DNS addresses")
		}
		if len(line) > 1024 {
			return errors.New("invalid lease record")
		}
		var r domainLease
		if e = json.Unmarshal(line, &r); e != nil {
			return e
		}
		name, e := canonicalDNSName(r.Name)
		if e != nil || name != r.Name || r.Slot < 2 || r.Slot > 131070 {
			return errors.New("invalid lease record")
		}
		if old, ok := l.names[name]; ok && old != r.Slot {
			return errors.New("duplicate lease name")
		}
		if old, ok := l.slots[r.Slot]; ok && old != name {
			return errors.New("duplicate lease address")
		}
		l.names[name] = r.Slot
		l.slots[r.Slot] = name
		if r.Slot >= l.next {
			l.next = r.Slot + 1
		}
		l.offset += int64(len(line))
	}
}
func (l *domainLeases) allocate(name string) (uint32, error) {
	l.mu.Lock()
	defer l.mu.Unlock()
	if n, ok := l.names[name]; ok {
		return n, nil
	}
	unlock, e := lockDomainJournal(l.file)
	if e != nil {
		return 0, e
	}
	defer unlock()
	if e = l.refresh(); e != nil {
		return 0, e
	}
	if n, ok := l.names[name]; ok {
		return n, nil
	}
	if l.next > 131070 {
		return 0, errors.New("domain DNS address namespace is full; no addresses were reused")
	}
	n := l.next
	line, _ := json.Marshal(domainLease{name, n})
	line = append(line, '\n')
	if _, e = l.file.WriteAt(line, l.offset); e != nil {
		return 0, e
	}
	l.offset += int64(len(line))
	l.next++
	l.names[name] = n
	l.slots[n] = name
	return n, nil
}
func leaseAddress(slot uint32, v6 bool) netip.Addr {
	if v6 {
		a := [16]byte{0xfd, 0x77, 0x61, 0x79, 0x6c, 0x69}
		binary.BigEndian.PutUint32(a[12:], slot)
		return netip.AddrFrom16(a)
	}
	v := uint32(0xc6120000) + slot
	var a [4]byte
	binary.BigEndian.PutUint32(a[:], v)
	return netip.AddrFrom4(a)
}
func leaseSlot(ip netip.Addr) (uint32, bool) {
	ip = ip.Unmap()
	if ip.Is4() {
		a := ip.As4()
		v := binary.BigEndian.Uint32(a[:])
		if v >= 0xc6120000 && v < 0xc6140000 {
			return v - 0xc6120000, true
		}
		return 0, false
	}
	a := ip.As16()
	base := leaseAddress(0, true).As16()
	for i := 0; i < 12; i++ {
		if a[i] != base[i] {
			return 0, false
		}
	}
	return binary.BigEndian.Uint32(a[12:]), true
}
func (l *domainLeases) lookup(ip netip.Addr) (string, bool, error) {
	n, reserved := leaseSlot(ip)
	if !reserved {
		return "", false, nil
	}
	l.mu.Lock()
	defer l.mu.Unlock()
	if name, ok := l.slots[n]; ok {
		return name, true, nil
	}
	unlock, e := lockDomainJournal(l.file)
	if e != nil {
		return "", true, e
	}
	defer unlock()
	if e = l.refresh(); e != nil {
		return "", true, e
	}
	if name, ok := l.slots[n]; ok {
		return name, true, nil
	}
	return "", true, errors.New("unrecognized virtual DNS address; retry DNS resolution")
}
