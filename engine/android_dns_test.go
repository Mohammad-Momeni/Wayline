package main

import (
	"bytes"
	"context"
	"encoding/binary"
	"errors"
	"io"
	"net"
	"strings"
	"testing"
	"time"

	"gvisor.dev/gvisor/pkg/tcpip"
	"gvisor.dev/gvisor/pkg/tcpip/adapters/gonet"
	"gvisor.dev/gvisor/pkg/tcpip/network/ipv4"
)

func TestAndroidIPv4DNSDoesNotAdvertiseIPv6OrHTTP3Hints(t *testing.T) {
	query := []byte{0x12, 0x34, 1, 0, 0, 1, 0, 0, 0, 0, 0, 1, 7, 'e', 'x', 'a', 'm', 'p', 'l', 'e', 4, 't', 'e', 's', 't', 0, 0, 28, 0, 1}
	for _, kind := range []uint16{28, 64, 65} {
		binary.BigEndian.PutUint16(query[len(query)-4:], kind)
		answer, err := bridgeDNS(context.Background(), query, nil, "")
		if err != nil || len(answer) != len(query) || !bytes.Equal(answer[12:], query[12:]) || answer[2] != 0x81 || answer[3] != 0x80 || answer[11] != 0 {
			t.Fatalf("invalid IPv4-only DNS answer, type=%d", kind)
		}
	}
	binary.BigEndian.PutUint16(query[len(query)-4:], 1)
	if ipv4DNSAnswer(query) != nil {
		t.Fatal("IPv4 DNS question was suppressed")
	}
}

func TestAndroidDNSWorksWithUDPOnlyCompanyResolver(t *testing.T) {
	vpn, network := testVPNWire(t)
	local := tcpip.FullAddress{NIC: 1, Addr: tcpip.AddrFrom4([4]byte{203, 0, 113, 53}), Port: 53}
	listener, err := gonet.DialUDP(network.Stack, &local, nil, ipv4.ProtocolNumber)
	if err != nil {
		t.Fatal(err)
	}
	defer listener.Close()
	query := []byte{0x12, 0x34, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 7, 'e', 'x', 'a', 'm', 'p', 'l', 'e', 4, 't', 'e', 's', 't', 0, 0, 1, 0, 1}
	answer := append([]byte(nil), query...)
	answer[2], answer[3] = 0x81, 0x80
	go func() {
		listener.SetReadDeadline(time.Now().Add(time.Second))
		data := make([]byte, 512)
		n, source, err := listener.ReadFrom(data)
		if err == nil && bytes.Equal(data[:n], query) {
			listener.WriteTo(answer, source)
		}
	}()
	ctx, cancel := context.WithTimeout(context.Background(), time.Second)
	defer cancel()
	reply, err := bridgeDNS(ctx, query, vpn, net.IPv4(203, 0, 113, 53).String())
	if err != nil || !bytes.Equal(reply, answer) {
		t.Fatalf("UDP-only DNS response failed: %v", err)
	}
}

func TestProxyDestinationResolutionUsesUDPOnlyCompanyDNS(t *testing.T) {
	vpn, network := testVPNWire(t)
	local := tcpip.FullAddress{NIC: 1, Addr: tcpip.AddrFrom4([4]byte{203, 0, 113, 53}), Port: 53}
	listener, err := gonet.DialUDP(network.Stack, &local, nil, ipv4.ProtocolNumber)
	if err != nil {
		t.Fatal(err)
	}
	defer listener.Close()
	go func() {
		listener.SetReadDeadline(time.Now().Add(time.Second))
		query := make([]byte, 1024)
		n, peer, err := listener.ReadFrom(query)
		if err != nil {
			return
		}
		end, kind := dnsQuestion(query[:n])
		if end == 0 || kind != 1 {
			return
		}
		answer := append([]byte(nil), query[:end]...)
		answer[2], answer[3] = 0x81, 0x80
		clear(answer[6:12])
		binary.BigEndian.PutUint16(answer[6:], 1)
		answer = append(answer, 0xc0, 0x0c, 0, 1, 0, 1, 0, 0, 0, 30, 0, 4, 203, 0, 113, 88)
		listener.WriteTo(answer, peer)
	}()
	ctx, cancel := context.WithTimeout(context.Background(), time.Second)
	defer cancel()
	ip, err := vpn.resolve(ctx, "example.test")
	if err != nil || ip != "203.0.113.88" {
		t.Fatalf("UDP-only destination lookup failed: %s %v", ip, err)
	}
}

func dnsQueryFor(name string) []byte {
	q := []byte{0x12, 0x34, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0}
	for _, label := range strings.Split(name, ".") {
		q = append(q, byte(len(label)))
		q = append(q, []byte(label)...)
	}
	return append(q, 0, 0, 1, 0, 1)
}

func TestAndroidPublicDNSUsesAfterChainAndPrivateSuffixStaysVPN(t *testing.T) {
	vpn, network := testVPNWire(t)
	vpn.suffixes = []string{"office.test"}
	vpn.androidDNSServer = "203.0.113.54"
	calls := 0
	vpn.androidDNSDial = func(ctx context.Context, kind, address string) (net.Conn, error) {
		calls++
		if kind != "tcp" || address != "203.0.113.54:53" {
			t.Errorf("Unexpected DNS exit: %s %s", kind, address)
		}
		c, s := net.Pipe()
		go func() {
			defer s.Close()
			s.SetDeadline(time.Now().Add(time.Second))
			var size [2]byte
			if _, err := io.ReadFull(s, size[:]); err != nil {
				return
			}
			q := make([]byte, binary.BigEndian.Uint16(size[:]))
			if _, err := io.ReadFull(s, q); err != nil {
				return
			}
			a := append([]byte(nil), q...)
			a[2], a[3] = 0x81, 0x80
			wire := binary.BigEndian.AppendUint16(nil, uint16(len(a)))
			s.Write(append(wire, a...))
		}()
		return c, nil
	}
	q := dnsQueryFor("public.test")
	a, err := bridgeDNS(context.Background(), q, vpn, "203.0.113.53")
	if err != nil || len(a) < 12 || calls != 1 {
		t.Fatalf("After DNS failed: calls=%d error=%v", calls, err)
	}
	local := tcpip.FullAddress{NIC: 1, Addr: tcpip.AddrFrom4([4]byte{203, 0, 113, 53}), Port: 53}
	listener, err := gonet.DialUDP(network.Stack, &local, nil, ipv4.ProtocolNumber)
	if err != nil {
		t.Fatal(err)
	}
	defer listener.Close()
	go func() {
		listener.SetReadDeadline(time.Now().Add(time.Second))
		q := make([]byte, 1024)
		n, peer, e := listener.ReadFrom(q)
		if e == nil {
			q[2], q[3] = 0x81, 0x80
			listener.WriteTo(q[:n], peer)
		}
	}()
	_, err = bridgeDNS(context.Background(), dnsQueryFor("host.office.test"), vpn, "203.0.113.53")
	if err != nil || calls != 1 {
		t.Fatalf("Private query left VPN resolver: calls=%d err=%v", calls, err)
	}
}

func TestAndroidDNSAfterFailureNeverFallsBackAndCancellationCloses(t *testing.T) {
	vpn, _ := testVPNWire(t)
	vpn.androidDNSServer = "203.0.113.54"
	sentinel := errors.New("exit offline")
	vpn.androidDNSDial = func(context.Context, string, string) (net.Conn, error) { return nil, sentinel }
	if _, err := bridgeDNS(context.Background(), dnsQueryFor("public.test"), vpn, "203.0.113.53"); !errors.Is(err, sentinel) {
		t.Fatalf("Unexpected raw fallback: %v", err)
	}
	peerDone := make(chan error, 1)
	seen := make(chan struct{})
	vpn.androidDNSDial = func(context.Context, string, string) (net.Conn, error) {
		c, s := net.Pipe()
		go func() {
			defer s.Close()
			data := make([]byte, 512)
			_, err := s.Read(data)
			close(seen)
			if err == nil {
				_, err = s.Read(data)
			}
			peerDone <- err
		}()
		return c, nil
	}
	ctx, cancel := context.WithCancel(context.Background())
	done := make(chan error, 1)
	go func() { _, err := bridgeDNS(ctx, dnsQueryFor("public.test"), vpn, "203.0.113.53"); done <- err }()
	<-seen
	cancel()
	select {
	case err := <-done:
		if err == nil {
			t.Fatal("Canceled DNS succeeded")
		}
	case <-time.After(time.Second):
		t.Fatal("DNS ignored cancellation")
	}
	select {
	case <-peerDone:
	case <-time.After(time.Second):
		t.Fatal("DNS socket remained open")
	}
}

func TestAndroidGatewayDNSNameBoundaries(t *testing.T) {
	for name, want := range map[string]bool{"host.office.test": true, "OFFICE.test": true, "office.test.public": false, "office.testevil": false, "localhost": true, "4.3.2.1.in-addr.arpa": true, "public.test": false} {
		if got := gatewayDNSName(dnsQueryFor(name), []string{".office.test."}); got != want {
			t.Errorf("%s private=%v, want %v", name, got, want)
		}
	}
}
