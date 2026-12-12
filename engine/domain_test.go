package main

import (
	"context"
	"encoding/binary"
	"encoding/json"
	"errors"
	"gvisor.dev/gvisor/pkg/tcpip"
	"io"
	"net"
	"net/netip"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"sync"
	"testing"
	"time"
)

func rule(name string, sub bool) DomainRule { return DomainRule{Domain: name, Subdomains: sub} }
func TestDomainPolicyBoundariesAndDisabled(t *testing.T) {
	p := DomainPolicy{Mode: "exclude", Rules: []DomainRule{rule("EXAMPLE.edu.", true)}}
	for _, name := range []string{"example.edu", "library.example.edu"} {
		if p.use(name, true) {
			t.Fatal(name)
		}
	}
	for _, name := range []string{"notexample.edu", "example.edu.evil.invalid", "other.edu"} {
		if !p.use(name, true) {
			t.Fatal(name)
		}
	}
	p.Rules[0].Subdomains = false
	if !p.use("library.example.edu", true) {
		t.Fatal("exact rule matched a subdomain")
	}
	off := false
	p.Mode = "include"
	p.Rules[0].Enabled = &off
	if p.active() || !p.use("other.edu", true) {
		t.Fatal("disabled include changed routing")
	}
	for _, v := range []string{"https://example.edu", "example.edu:443", "*.example.edu", "a..edu", "-a.edu"} {
		if _, e := canonicalDomain(v); e == nil {
			t.Fatal(v)
		}
	}
}
func TestDomainLeaseSharedJournalAndReconnect(t *testing.T) {
	path := filepath.Join(t.TempDir(), "leases.jsonl")
	a, e := openDomainLeases(path)
	if e != nil {
		t.Fatal(e)
	}
	b, e := openDomainLeases(path)
	if e != nil {
		t.Fatal(e)
	}
	var wg sync.WaitGroup
	errs := make(chan error, 20)
	for i := 0; i < 20; i++ {
		wg.Add(1)
		go func(i int) {
			defer wg.Done()
			l := a
			if i%2 == 0 {
				l = b
			}
			_, e := l.allocate(strings.Repeat("a", i+1) + ".example")
			if e != nil {
				errs <- e
			}
		}(i)
	}
	wg.Wait()
	close(errs)
	for e := range errs {
		t.Fatal(e)
	}
	slot, e := a.allocate("university.example")
	if e != nil {
		t.Fatal(e)
	}
	a.close()
	b.close()
	c, e := openDomainLeases(path)
	if e != nil {
		t.Fatal(e)
	}
	defer c.close()
	again, e := c.allocate("university.example")
	if e != nil || again != slot {
		t.Fatal(again, e)
	}
	for _, v6 := range []bool{false, true} {
		name, reserved, e := c.lookup(leaseAddress(slot, v6))
		if e != nil || !reserved || name != "university.example" {
			t.Fatal(name, e)
		}
	}
	if _, _, e := c.lookup(leaseAddress(100000, false)); e == nil {
		t.Fatal("unknown address was accepted")
	}
}
func domainQuestion(name string, kind uint16) []byte {
	q := make([]byte, 12)
	q[0] = 0x12
	q[1] = 0x34
	q[2] = 1
	q[5] = 1
	for _, l := range strings.Split(name, ".") {
		q = append(q, byte(len(l)))
		q = append(q, l...)
	}
	q = append(q, 0)
	q = binary.BigEndian.AppendUint16(q, kind)
	return binary.BigEndian.AppendUint16(q, 1)
}
func realDomainAnswer(q []byte) []byte {
	_, kind := dnsQuestion(q)
	answer := dnsEmpty(q, 0)
	binary.BigEndian.PutUint16(answer[6:8], 1)
	answer = append(answer, 0xc0, 0x0c)
	answer = binary.BigEndian.AppendUint16(answer, kind)
	answer = binary.BigEndian.AppendUint16(answer, 1)
	answer = binary.BigEndian.AppendUint32(answer, 60)
	ip := netip.MustParseAddr("203.0.113.77")
	if kind == 28 {
		ip = netip.MustParseAddr("2001:db8::77")
	}
	answer = binary.BigEndian.AppendUint16(answer, uint16(len(ip.AsSlice())))
	return append(answer, ip.AsSlice()...)
}

type domainRecorder struct {
	sync.Mutex
	calls []string
	fail  bool
}

func (r *domainRecorder) dial(label string) Dial {
	return func(ctx context.Context, network, address string) (net.Conn, error) {
		if network == "udp" {
			return nil, errors.New("use TCP DNS in fixture")
		}
		r.Lock()
		r.calls = append(r.calls, label+" "+network+" "+address)
		fail := r.fail
		r.Unlock()
		if fail {
			return nil, errors.New("fixture offline")
		}
		a, b := net.Pipe()
		go func() {
			defer b.Close()
			if strings.HasSuffix(address, ":53") {
				var size [2]byte
				if _, e := io.ReadFull(b, size[:]); e != nil {
					return
				}
				q := make([]byte, binary.BigEndian.Uint16(size[:]))
				if _, e := io.ReadFull(b, q); e != nil {
					return
				}
				name, _, _, _ := dnsName(q)
				r.Lock()
				r.calls = append(r.calls, label+" DNS "+name)
				r.Unlock()
				answer := realDomainAnswer(q)
				b.Write(append(binary.BigEndian.AppendUint16(nil, uint16(len(answer))), answer...))
			} else {
				io.Copy(b, b)
			}
		}()
		return a, nil
	}
}
func (r *domainRecorder) reset() { r.Lock(); r.calls = nil; r.Unlock() }
func (r *domainRecorder) contains(v string) bool {
	r.Lock()
	defer r.Unlock()
	for _, s := range r.calls {
		if strings.Contains(s, v) {
			return true
		}
	}
	return false
}
func domainFixture(t *testing.T) (*domainRouter, *domainRecorder) {
	t.Helper()
	rec := new(domainRecorder)
	c := Config{DomainPolicy: DomainPolicy{Mode: "exclude", Rules: []DomainRule{rule("university.example", true)}}, DomainLeaseFile: filepath.Join(t.TempDir(), "leases.jsonl"), DirectDNS: []string{"192.0.2.53"}, After: []Hop{{Type: "socks5"}}}
	v := &vpnDialer{fallback: rec.dial("vpn"), dns: []string{"192.0.2.54"}}
	r, e := newDomainRouter(c, rec.dial("direct"), v, map[uint8]Dial{0: rec.dial("vpn"), 1: rec.dial("exit")}, v.dns)
	if e != nil {
		t.Fatal(e)
	}
	t.Cleanup(r.leases.close)
	return r, rec
}
func answerIP(t *testing.T, r *domainRouter, name string, kind uint16) netip.Addr {
	t.Helper()
	answer, e := r.answer(context.Background(), domainQuestion(name, kind))
	if e != nil {
		t.Fatal(e)
	}
	size := 4
	if kind == 28 {
		size = 16
	}
	ip, ok := netip.AddrFromSlice(answer[len(answer)-size:])
	if !ok {
		t.Fatal("bad synthetic answer")
	}
	return ip
}
func TestDomainDNSAndTrafficDoNotBypassSharedIP(t *testing.T) {
	r, rec := domainFixture(t)
	uni := answerIP(t, r, "university.example", 1)
	other := answerIP(t, r, "other.example", 1)
	if uni == other {
		t.Fatal("shared real IP collapsed two domain leases")
	}
	if !rec.contains("direct DNS university.example") || !rec.contains("vpn DNS other.example") {
		t.Fatal(rec.calls)
	}
	rec.reset()
	a, e := r.dial(1, false)(context.Background(), "tcp", net.JoinHostPort(uni.String(), "443"))
	if e != nil {
		t.Fatal(e)
	}
	a.Close()
	b, e := r.dial(1, false)(context.Background(), "tcp", net.JoinHostPort(other.String(), "443"))
	if e != nil {
		t.Fatal(e)
	}
	b.Close()
	if !rec.contains("direct tcp university.example:443") || !rec.contains("exit tcp other.example:443") {
		t.Fatal(rec.calls)
	}
	rec.reset()
	a, e = r.dial(1, false)(context.Background(), "tcp", "203.0.113.77:443")
	if e != nil {
		t.Fatal(e)
	}
	a.Close()
	if rec.contains("direct") {
		t.Fatal("unclassified real/shared IP bypassed")
	}
}
func TestDomainIPv6DirectAndAppPriority(t *testing.T) {
	r, rec := domainFixture(t)
	v6 := answerIP(t, r, "university.example", 28)
	rec.reset()
	a, e := r.dial(1, false)(context.Background(), "tcp", net.JoinHostPort(v6.String(), "443"))
	if e != nil {
		t.Fatal(e)
	}
	a.Close()
	if !rec.contains("direct tcp6 university.example:443") {
		t.Fatal(rec.calls)
	}
	r.config.DomainPolicy = DomainPolicy{Mode: "include", Rules: []DomainRule{rule("university.example", false)}}
	rec.reset()
	a, e = r.dial(1, true)(context.Background(), "tcp", "university.example:443")
	if e != nil {
		t.Fatal(e)
	}
	a.Close()
	if !rec.contains("exit tcp university.example:443") {
		t.Fatal("app exclusion overrode explicit domain inclusion", rec.calls)
	}
	r.config.DomainPolicy = DomainPolicy{}
	r.config.After[0].DomainPolicy = DomainPolicy{Mode: "include", Rules: []DomainRule{rule("university.example", false)}}
	rec.reset()
	a, e = r.dial(0, false)(context.Background(), "tcp", "university.example:443")
	if e != nil {
		t.Fatal(e)
	}
	a.Close()
	if !rec.contains("exit tcp university.example:443") {
		t.Fatal("hop app exclusion overrode domain inclusion")
	}
}
func TestDomainDNSFailureNeverUsesVPNFallback(t *testing.T) {
	r, rec := domainFixture(t)
	rec.fail = true
	if _, e := r.answer(context.Background(), domainQuestion("university.example", 1)); e == nil {
		t.Fatal("accepted failed direct DNS")
	}
	if rec.contains("vpn") || rec.contains("exit") {
		t.Fatal("direct DNS leaked to another route")
	}
}
func TestDisabledDomainRulesLeaveTUNConfigUnchanged(t *testing.T) {
	a := Config{ListenPort: 1080}
	b := a
	off := false
	b.DomainPolicy = DomainPolicy{Mode: "include", Rules: []DomainRule{{Domain: "example.edu", Enabled: &off}}}
	x, _ := json.Marshal(tunConfig(a, []string{"192.0.2.53"}, nil, 1081))
	y, _ := json.Marshal(tunConfig(b, []string{"192.0.2.53"}, nil, 1081))
	if string(x) != string(y) {
		t.Fatal("disabled rules changed legacy TUN config")
	}
}
func TestDomainTUNUsesHostnameAwareAppDefaults(t *testing.T) {
	binary := os.Getenv("WAYLINE_SINGBOX")
	if binary == "" {
		t.Skip("set WAYLINE_SINGBOX")
	}
	for _, hops := range [][]Hop{nil, {{Type: "socks5", Host: "proxy.example", Port: 1080, DomainPolicy: DomainPolicy{Mode: "exclude", Rules: []DomainRule{rule("library.example", false)}}}}} {
		c := Config{DomainPolicy: DomainPolicy{Mode: "exclude", Rules: []DomainRule{rule("university.example", true)}}, ListenPort: 1080, After: hops, AppFilterMode: "exclude", AppFilterApps: []string{"browser"}, domainDNSPort: 1095, domainDirectPort: 1096}
		p, e := planProfileHopRoutes(hops, "all", nil, false)
		if e != nil {
			t.Fatal(e)
		}
		if e = addDomainRoutes(c, p); e != nil {
			t.Fatal(e)
		}
		c.hopPlan = p
		c.hopRoutePorts = map[uint8]int{0: 1097}
		config := tunConfig(c, []string{"192.0.2.53"}, nil, 1090)
		data, _ := json.Marshal(config)
		if !strings.Contains(string(data), "app-default-direct") || strings.Contains(string(data), "ipv4_only") {
			t.Fatal(string(data))
		}
		path := filepath.Join(t.TempDir(), "config.json")
		os.WriteFile(path, data, 0600)
		cmd := exec.Command(binary, "check", "-c", path)
		configureProcess(cmd)
		if out, e := cmd.CombinedOutput(); e != nil {
			t.Fatalf("domain TUN config invalid: %v %s", e, out)
		}
	}
}
func TestAndroidDomainBridgeIPv4AndIPv6TCP(t *testing.T) {
	for _, v6 := range []bool{false, true} {
		t.Run(map[bool]string{false: "IPv4", true: "IPv6"}[v6], func(t *testing.T) {
			r, rec := domainFixture(t)
			r.gateway.domains = r
			slot, e := r.leases.allocate("university.example")
			if e != nil {
				t.Fatal(e)
			}
			ip := leaseAddress(slot, v6)
			s := newSyntheticAndroidOptions(t, r.dial(1, false), r.gateway, "192.0.2.53", true, false, r.routes)
			ctx, cancel := context.WithTimeout(context.Background(), 3*time.Second)
			defer cancel()
			client, e := s.host.DialTCP(ctx, &tcpip.FullAddress{NIC: 1, Addr: tcpip.AddrFromSlice(ip.AsSlice()), Port: 443})
			if e != nil {
				t.Fatal(e)
			}
			defer client.Close()
			client.SetDeadline(time.Now().Add(2 * time.Second))
			client.Write([]byte("domain roundtrip"))
			data := make([]byte, 16)
			if _, e = io.ReadFull(client, data); e != nil || string(data) != "domain roundtrip" {
				t.Fatal(string(data), e)
			}
			if !rec.contains("direct tcp") {
				t.Fatal(rec.calls)
			}
		})
	}
}
func TestAndroidDomainBridgeDirectUDP443BothFamilies(t *testing.T) {
	for _, v6 := range []bool{false, true} {
		t.Run(map[bool]string{false: "IPv4", true: "IPv6"}[v6], func(t *testing.T) {
			r, _ := domainFixture(t)
			network, address := "udp4", "127.0.0.1:0"
			if v6 {
				network, address = "udp6", "[::1]:0"
			}
			echo, e := net.ListenPacket(network, address)
			if e != nil {
				t.Fatal(e)
			}
			defer echo.Close()
			go func() {
				b := make([]byte, 1024)
				for {
					n, peer, e := echo.ReadFrom(b)
					if e != nil {
						return
					}
					echo.WriteTo(b[:n], peer)
				}
			}()
			r.direct = func(ctx context.Context, n, a string) (net.Conn, error) {
				if !strings.HasPrefix(n, "udp") {
					return nil, errors.New("unexpected direct TCP")
				}
				return (&net.Dialer{}).DialContext(ctx, network, echo.LocalAddr().String())
			}
			r.gateway.domains = r
			slot, e := r.leases.allocate("university.example")
			if e != nil {
				t.Fatal(e)
			}
			ip := leaseAddress(slot, v6)
			s := newSyntheticAndroidOptions(t, r.dial(1, false), r.gateway, "192.0.2.53", true, false, r.routes)
			client, e := s.host.DialUDP(context.Background(), &tcpip.FullAddress{NIC: 1, Addr: tcpip.AddrFromSlice(ip.AsSlice()), Port: 443})
			if e != nil {
				t.Fatal(e)
			}
			defer client.Close()
			client.SetDeadline(time.Now().Add(2 * time.Second))
			client.Write([]byte("udp bypass"))
			b := make([]byte, 32)
			n, e := client.Read(b)
			if e != nil || string(b[:n]) != "udp bypass" {
				t.Fatal(string(b[:n]), e)
			}
		})
	}
}

func TestDomainDNSBypassesOnlySelectedAfterHop(t *testing.T) {
	r, rec := domainFixture(t)
	r.config.DomainPolicy = DomainPolicy{}
	r.config.After[0].DomainPolicy = DomainPolicy{Mode: "exclude", Rules: []DomainRule{rule("university.example", false)}}
	r.gateway.androidDNSDial = r.routes[1]
	r.gateway.androidDNSServer = "192.0.2.55"
	answerIP(t, r, "university.example", 1)
	if !rec.contains("vpn DNS university.example") || rec.contains("exit DNS university.example") || rec.contains("direct") {
		t.Fatal(rec.calls)
	}
	rec.reset()
	answerIP(t, r, "other.example", 1)
	if !rec.contains("exit DNS other.example") {
		t.Fatal("unmatched DNS path changed", rec.calls)
	}
}
func TestUnknownOwnerOnlyUsesExplicitDomainBypass(t *testing.T) {
	r, rec := domainFixture(t)
	a, e := r.flaggedDial(1, 4)(context.Background(), "tcp", "university.example:443")
	if e != nil {
		t.Fatal(e)
	}
	a.Close()
	if !rec.contains("direct") {
		t.Fatal(rec.calls)
	}
	rec.reset()
	if _, e = r.flaggedDial(1, 4)(context.Background(), "tcp", "other.example:443"); e == nil {
		t.Fatal("unknown app acquired an inferred route")
	}
	if len(rec.calls) != 0 {
		t.Fatal(rec.calls)
	}
}

func TestDirectDomainDNSWorksWithUDPOnlyPhysicalResolver(t *testing.T) {
	r, _ := domainFixture(t)
	r.direct = func(ctx context.Context, network, address string) (net.Conn, error) {
		if network != "udp" {
			t.Error("successful direct UDP DNS unexpectedly fell back")
			return nil, errors.New("TCP blocked")
		}
		a, b := net.Pipe()
		go func() {
			defer b.Close()
			data := make([]byte, 4096)
			n, e := b.Read(data)
			if e == nil {
				b.Write(realDomainAnswer(data[:n]))
			}
		}()
		return a, nil
	}
	answerIP(t, r, "university.example", 1)
}
func TestIPv4MappedVirtualAddressDoesNotForceIPv6(t *testing.T) {
	r, _ := domainFixture(t)
	slot, e := r.leases.allocate("university.example")
	if e != nil {
		t.Fatal(e)
	}
	mapped := "[::ffff:" + leaseAddress(slot, false).String() + "]:443"
	_, _, force, e := r.target(mapped, 1, false)
	if e != nil || force {
		t.Fatal("IPv4-mapped DNS lease incorrectly forced IPv6", e)
	}
}
