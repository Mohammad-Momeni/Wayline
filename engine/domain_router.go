package main

import (
	"context"
	"encoding/binary"
	"errors"
	"fmt"
	"io"
	"net"
	"net/netip"
	"strconv"
	"strings"
	"sync"
	"time"
)

type domainRouter struct {
	config    Config
	leases    *domainLeases
	direct    Dial
	gateway   *vpnDialer
	routes    map[uint8]Dial
	dns       []string
	directDNS []string
}

func newDomainRouter(c Config, direct Dial, gateway *vpnDialer, routes map[uint8]Dial, dns []string) (*domainRouter, error) {
	l, e := openDomainLeases(c.DomainLeaseFile)
	if e != nil {
		return nil, e
	}
	servers := append([]string(nil), c.DirectDNS...)
	if len(servers) == 0 {
		servers = append(servers, c.BootstrapDNS...)
	}
	if len(servers) == 0 {
		servers = []string{"1.1.1.1"}
	}
	if len(dns) == 0 {
		dns = []string{"1.1.1.1"}
	}
	return &domainRouter{c, l, direct, gateway, routes, dns, servers}, nil
}
func (r *domainRouter) target(address string, mask uint8, appDirect bool) (Dial, string, bool, error) {
	host, port, e := net.SplitHostPort(address)
	if e != nil {
		return nil, "", false, e
	}
	fake6 := false
	name := ""
	if ip, e := netip.ParseAddr(host); e == nil {
		var reserved bool
		name, reserved, e = r.leases.lookup(ip)
		if e != nil {
			return nil, "", false, e
		}
		fake6 = reserved && ip.Is6() && !ip.Is4In6()
		if !reserved {
			name = ip.Unmap().String()
		}
	} else {
		name, e = canonicalDomain(host)
		if e != nil {
			return nil, "", false, e
		}
	}
	physical := appDirect
	if name != "" {
		physical = !r.config.DomainPolicy.use(name, !appDirect)
		if !physical {
			mask = r.config.domainMask(name, mask)
		}
		address = net.JoinHostPort(name, port)
	}
	if physical {
		return r.direct, address, fake6, nil
	}
	dial := r.routes[mask]
	if dial == nil {
		return nil, "", false, errors.New("domain policy requested an unavailable chain")
	}
	return dial, address, false, nil
}
func (r *domainRouter) dial(mask uint8, appDirect bool) Dial {
	return func(ctx context.Context, network, address string) (net.Conn, error) {
		dial, target, force6, e := r.target(address, mask, appDirect)
		if e != nil {
			return nil, e
		}
		// Decide UDP permission after domain rules, not from the originating app.
		selectedMask := mask
		host, _, _ := net.SplitHostPort(target)
		physical := appDirect
		if host != "" {
			physical = !r.config.DomainPolicy.use(host, !appDirect)
			if !physical {
				selectedMask = r.config.domainMask(host, selectedMask)
			}
		}
		if strings.HasPrefix(network, "udp") && !physical && (selectedMask != 0 || r.gateway.tcpOnly) {
			return nil, errors.New("selected proxy chain does not support UDP")
		}
		if force6 {
			if network == "tcp" {
				network = "tcp6"
			}
			if network == "udp" {
				network = "udp6"
			}
		}
		return dial(ctx, network, target)
	}
}
func dnsName(query []byte) (string, uint16, int, error) {
	end, kind := dnsQuestion(query)
	if end == 0 || query[2]&0xf8 != 0 || binary.BigEndian.Uint16(query[end-2:end]) != 1 {
		return "", 0, 0, errors.New("invalid DNS question")
	}
	labels := []string{}
	for p := 12; query[p] != 0; {
		n := int(query[p])
		p++
		labels = append(labels, string(query[p:p+n]))
		p += n
	}
	if len(labels) == 0 {
		return "", kind, end, nil
	}
	name, e := canonicalDNSName(strings.Join(labels, "."))
	return name, kind, end, e
}
func dnsEmpty(query []byte, rcode byte) []byte {
	end, _ := dnsQuestion(query)
	if end == 0 {
		return nil
	}
	out := append([]byte(nil), query[:end]...)
	out[2] = 0x80 | query[2]&1
	out[3] = 0x80 | rcode
	clear(out[6:12])
	return out
}
func skipDNSName(data []byte, p int) (int, error) {
	for steps := 0; steps < 128; steps++ {
		if p >= len(data) {
			break
		}
		n := int(data[p])
		p++
		if n == 0 {
			return p, nil
		}
		if n&0xc0 == 0xc0 {
			if p < len(data) {
				return p + 1, nil
			}
			break
		}
		if n > 63 || p+n > len(data) {
			break
		}
		p += n
	}
	return 0, errors.New("invalid DNS record name")
}
func dnsHasAddress(answer []byte, kind uint16) bool {
	end, _ := dnsQuestion(answer)
	if end == 0 || answer[3]&15 != 0 {
		return false
	}
	p := end
	for i := 0; i < int(binary.BigEndian.Uint16(answer[6:8])); i++ {
		var e error
		p, e = skipDNSName(answer, p)
		if e != nil || p+10 > len(answer) {
			return false
		}
		t := binary.BigEndian.Uint16(answer[p:])
		class := binary.BigEndian.Uint16(answer[p+2:])
		n := int(binary.BigEndian.Uint16(answer[p+8:]))
		p += 10
		if p+n > len(answer) {
			return false
		}
		if t == kind && class == 1 && (kind == 1 && n == 4 || kind == 28 && n == 16) {
			return true
		}
		p += n
	}
	return false
}
func (r *domainRouter) answer(ctx context.Context, query []byte) ([]byte, error) {
	name, kind, end, e := dnsName(query)
	if e != nil {
		return nil, e
	}
	if name == "" {
		raw := *r.gateway
		raw.domains = nil
		return bridgeDNS(ctx, query, &raw, r.dns[0])
	}
	// Suppress HTTPS/SVCB hints, which could circumvent the per-name address.
	if kind == 64 || kind == 65 {
		return dnsEmpty(query, 0), nil
	}
	physical := !r.config.DomainPolicy.use(name, true)
	mask := r.config.domainMask(name, uint8((1<<len(r.config.After))-1))
	var answer []byte
	if physical {
		for _, server := range r.directDNS {
			answer, e = bridgeDirectDNS(ctx, query, r.direct, server)
			if e == nil {
				break
			}
		}
	} else {
		raw := *r.gateway
		raw.domains = nil
		full := uint8((1 << len(r.config.After)) - 1)
		override := mask != full
		if r.config.AfterDomainPolicy.active() && r.config.AfterDomainPolicy.Mode == "include" {
			override = true
		}
		for _, h := range r.config.After {
			if h.DomainPolicy.active() && h.DomainPolicy.Mode == "include" {
				override = true
			}
		}
		if !override {
			answer, e = bridgeDNS(ctx, query, &raw, r.dns[0])
		} else if mask == 0 || r.config.AndroidLocalExit || r.config.localExitExecutable != "" {
			raw.androidDNSDial = nil
			answer, e = bridgeDNS(ctx, query, &raw, r.dns[0])
		} else {
			server := "1.1.1.1"
			if len(r.config.DNS) > 0 {
				server = r.config.DNS[0]
			}
			answer, e = bridgeDNSOverTCP(ctx, query, r.routes[mask], server)
		}
	}

	if e != nil {
		return nil, e
	}
	if net.ParseIP(name) != nil || kind != 1 && kind != 28 || !dnsHasAddress(answer, kind) {
		return answer, nil
	}
	slot, e := r.leases.allocate(name)
	if e != nil {
		return nil, e
	}
	ip := leaseAddress(slot, kind == 28)
	result := dnsEmpty(query, 0)
	binary.BigEndian.PutUint16(result[6:8], 1)
	result = append(result, 0xc0, 0x0c)
	result = binary.BigEndian.AppendUint16(result, kind)
	result = binary.BigEndian.AppendUint16(result, 1)
	result = binary.BigEndian.AppendUint32(result, 30)
	result = binary.BigEndian.AppendUint16(result, uint16(len(ip.AsSlice())))
	result = append(result, ip.AsSlice()...)
	_ = end
	return result, nil
}
func hopDomainRulesActive(hops []Hop) bool {
	for _, h := range hops {
		if h.DomainPolicy.active() {
			return true
		}
	}
	return false
}
func startDomainDNS(parent context.Context, r *domainRouter) (int, func(), error) {
	l, e := net.Listen("tcp4", "127.0.0.1:0")
	if e != nil {
		return 0, nil, e
	}
	ctx, cancel := context.WithCancel(parent)
	var workers sync.WaitGroup
	slots := make(chan struct{}, 64)
	workers.Add(1)
	go func() {
		defer workers.Done()
		for {
			c, e := l.Accept()
			if e != nil {
				return
			}
			select {
			case slots <- struct{}{}:
			default:
				c.Close()
				continue
			}
			workers.Add(1)
			go func() {
				defer workers.Done()
				defer func() { <-slots }()
				defer c.Close()
				stop := context.AfterFunc(ctx, func() { c.Close() })
				defer stop()
				for {
					c.SetDeadline(time.Now().Add(20 * time.Second))
					var size [2]byte
					if _, e := io.ReadFull(c, size[:]); e != nil {
						return
					}
					query := make([]byte, binary.BigEndian.Uint16(size[:]))
					if _, e := io.ReadFull(c, query); e != nil {
						return
					}
					answer, e := r.answer(ctx, query)
					if e != nil {
						answer = dnsEmpty(query, 2)
					}
					if len(answer) == 0 {
						return
					}
					wire := binary.BigEndian.AppendUint16(nil, uint16(len(answer)))
					if _, e := io.Copy(c, strings.NewReader(string(append(wire, answer...)))); e != nil {
						return
					}
				}
			}()
		}
	}()
	stopWatch := context.AfterFunc(ctx, func() { l.Close() })
	var once sync.Once
	stop := func() { once.Do(func() { cancel(); l.Close(); workers.Wait(); stopWatch() }) }
	return l.Addr().(*net.TCPAddr).Port, stop, nil
}
func directDomainResolver(c Config, transport *net.Dialer) *net.Resolver {
	return &net.Resolver{PreferGo: true, StrictErrors: true, Dial: func(ctx context.Context, network, _ string) (net.Conn, error) {
		servers := c.DirectDNS
		if len(servers) == 0 {
			servers = c.BootstrapDNS
		}
		if len(servers) == 0 {
			servers = []string{"1.1.1.1"}
		}
		var last error
		for _, server := range servers {
			if net.ParseIP(server) == nil {
				return nil, fmt.Errorf("invalid direct DNS server")
			}
			conn, e := transport.DialContext(ctx, network, net.JoinHostPort(server, strconv.Itoa(53)))
			if e == nil {
				return conn, nil
			}
			last = e
		}
		return nil, last
	}}
}

func (r *domainRouter) udpAllowed(address string, mask uint8, appDirect bool) bool {
	host, _, e := net.SplitHostPort(address)
	if e != nil {
		return false
	}
	name := host
	if ip, e := netip.ParseAddr(host); e == nil {
		var reserved bool
		name, reserved, e = r.leases.lookup(ip)
		if e != nil {
			return false
		}
		if !reserved {
			name = ip.Unmap().String()
		}
	}
	if !r.config.DomainPolicy.use(name, !appDirect) {
		return true
	}
	return r.config.domainMask(name, mask) == 0 && !r.gateway.tcpOnly
}
func (r *domainRouter) raw(dial Dial) Dial {
	return func(ctx context.Context, network, address string) (net.Conn, error) {
		host, port, e := net.SplitHostPort(address)
		if e != nil {
			return nil, e
		}
		if ip, e := netip.ParseAddr(host); e == nil {
			if name, reserved, e := r.leases.lookup(ip); e != nil {
				return nil, e
			} else if reserved {
				address = net.JoinHostPort(name, port)
			}
		}
		return dial(ctx, network, address)
	}
}

// Unknown owners may still use an explicit whole-connection bypass. They never
// get an inferred app route or permission to skip an unrelated hop.
func (r *domainRouter) flaggedDial(mask, flags uint8) Dial {
	if flags&2 != 0 {
		return r.raw(r.gateway.DialContext)
	}
	if flags&4 == 0 {
		return r.dial(mask, flags&1 != 0)
	}
	return func(ctx context.Context, network, address string) (net.Conn, error) {
		host, _, e := net.SplitHostPort(address)
		if e != nil {
			return nil, e
		}
		if ip, e := netip.ParseAddr(host); e == nil {
			var reserved bool
			host, reserved, e = r.leases.lookup(ip)
			if e != nil {
				return nil, e
			}
			if !reserved {
				host = ip.Unmap().String()
			}
		}
		name, e := canonicalDomain(host)
		if e != nil || !r.config.DomainPolicy.active() || r.config.DomainPolicy.use(name, true) {
			return nil, errors.New("app identity unavailable; no explicit domain bypass")
		}
		return r.dial(mask, false)(ctx, network, address)
	}
}

// Physical DHCP resolvers do not always admit TCP. Try UDP on the same
// direct path first, and use TCP only for loss/truncation; never switch routes.
func bridgeDirectDNS(ctx context.Context, query []byte, dial Dial, server string) ([]byte, error) {
	lookup, cancel := context.WithTimeout(ctx, 700*time.Millisecond)
	conn, e := dial(lookup, "udp", net.JoinHostPort(server, "53"))
	if e == nil {
		deadline, _ := lookup.Deadline()
		conn.SetDeadline(deadline)
		stop := context.AfterFunc(lookup, func() { conn.Close() })
		_, e = conn.Write(query)
		answer := make([]byte, 65535)
		if e == nil {
			var n int
			n, e = conn.Read(answer)
			answer = answer[:n]
		}
		stop()
		conn.Close()
		cancel()
		end, _ := dnsQuestion(query)
		if e == nil && len(answer) >= 12 && len(answer) >= end && answer[0] == query[0] && answer[1] == query[1] && answer[2]&0x82 == 0x80 && string(answer[12:end]) == string(query[12:end]) {
			return answer, nil
		}
	} else {
		cancel()
	}
	return bridgeDNSOverTCP(ctx, query, dial, server)
}
