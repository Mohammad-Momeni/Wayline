package main

import (
	"bufio"
	"context"
	"encoding/binary"
	"encoding/json"
	"fmt"
	"io"
	"net"
	"net/http"
	"os"
	"os/exec"
	"path/filepath"
	"reflect"
	"strings"
	"sync"
	"testing"
	"time"

	"gvisor.dev/gvisor/pkg/tcpip"
	"gvisor.dev/gvisor/pkg/tcpip/stack"
)

func TestHopAppCombinations(t *testing.T) {
	hops := []Hop{{AppFilterMode: "include", AppFilterApps: []string{"A", "B"}}, {AppFilterMode: "exclude", AppFilterApps: []string{"B"}}, {}}
	for app, want := range map[string]uint8{"A": 7, "B": 5, "C": 6} {
		if got := hopMask(hops, app, false); got != want {
			t.Fatalf("%s: mask %d, want %d", app, got, want)
		}
	}
	p, err := planHopRoutes(hops, false)
	if err != nil {
		t.Fatal(err)
	}
	if p.Default != 6 || !reflect.DeepEqual(p.Apps[7], []string{"A"}) || !reflect.DeepEqual(p.Apps[5], []string{"B"}) {
		t.Fatalf("wrong plan %+v", p)
	}
	if hopMask(hops, "a", true) != 7 || hopMask(hops, "a", false) != 6 {
		t.Fatal("platform path comparison lost")
	}
	if hopMask([]Hop{{AppFilterMode: "include"}}, "unknown", false) != 0 {
		t.Fatal("empty include should select no apps")
	}
	if hopMask([]Hop{{AppFilterMode: "exclude"}}, "unknown", false) != 1 {
		t.Fatal("empty exclude should select all apps")
	}
}
func TestHopSubsetsStayInsideVPN(t *testing.T) {
	paths := make(chan []string, 8)
	vpn := Dial(func(ctx context.Context, network, address string) (net.Conn, error) {
		client, server := net.Pipe()
		go func() {
			defer server.Close()
			server.SetDeadline(time.Now().Add(3 * time.Second))
			path := []string{}
			if address != "target.test:443" {
				path = append(path, address)
				reader := bufio.NewReader(server)
				for {
					req, err := http.ReadRequest(reader)
					if err != nil {
						return
					}
					if _, err = io.WriteString(server, "HTTP/1.1 200 OK\r\n\r\n"); err != nil {
						return
					}
					if req.Host == "target.test:443" {
						break
					}
					path = append(path, req.Host)
				}
			}
			paths <- path
			buf := make([]byte, 4)
			if _, err := io.ReadFull(server, buf); err == nil {
				io.WriteString(server, strings.ToUpper(string(buf)))
			}
		}()
		return client, nil
	})
	direct := Dial(func(context.Context, string, string) (net.Conn, error) {
		return nil, fmt.Errorf("traffic leaked outside VPN")
	})
	hops := []Hop{{Type: "http", Host: "one.test", Port: 80, AppFilterMode: "include", AppFilterApps: []string{"A", "C"}}, {Type: "http", Host: "two.test", Port: 80, AppFilterMode: "include", AppFilterApps: []string{"B", "C"}}}
	p, err := planHopRoutes(hops, false)
	if err != nil {
		t.Fatal(err)
	}
	routes, stop, _, err := prepareHopRoutes(context.Background(), vpn, direct, hops, p, false)
	if err != nil {
		t.Fatal(err)
	}
	defer stop()
	for mask, want := range map[uint8][]string{0: {}, 1: {"one.test:80"}, 2: {"two.test:80"}, 3: {"one.test:80", "two.test:80"}} {
		conn, err := routes[mask](context.Background(), "tcp", "target.test:443")
		if err != nil {
			t.Fatal(err)
		}
		testExchange(t, conn, "ping")
		conn.Close()
		if got := <-paths; !reflect.DeepEqual(got, want) {
			t.Fatalf("mask %d path %v, want %v", mask, got, want)
		}
	}
}
func TestHopTUNRulesAndBundledHelper(t *testing.T) {
	hops := []Hop{{Type: "http", Host: "one.test", Port: 80, AppFilterMode: "include", AppFilterApps: []string{`C:\Apps\browser.exe`}}}
	plan, _ := planHopRoutes(hops, true)
	c := Config{ListenPort: 1080, After: hops, hopPlan: plan, hopRoutePorts: map[uint8]int{0: 1090, 1: 1080}, AppFilterMode: "exclude", AppFilterApps: []string{`C:\Apps\outside.exe`}}
	config := tunConfig(c, []string{"198.51.100.53"}, []string{"127.0.0.0/8"}, 1090)
	if config["route"].(map[string]any)["final"] != "raw-vpn" {
		t.Fatal("unselected apps must remain on raw VPN")
	}
	if binary := os.Getenv("WAYLINE_SINGBOX"); binary != "" {
		data, _ := json.Marshal(config)
		file := filepath.Join(t.TempDir(), "routes.json")
		os.WriteFile(file, data, 0600)
		if out, err := exec.Command(binary, "check", "-c", file).CombinedOutput(); err != nil {
			t.Fatalf("invalid helper config: %v %s", err, out)
		}
	}
}

func TestPartialHopRulesKeepGlobalAppFilteringAndRawRoutes(t *testing.T) {
	hops := []Hop{
		{Type: "http", Host: "one.test", Port: 80, AppFilterMode: "include", AppFilterApps: []string{"/usr/bin/browser", "/usr/bin/raw"}},
		{Type: "http", Host: "two.test", Port: 80, AppFilterMode: "exclude", AppFilterApps: []string{"/usr/bin/player", "/usr/bin/raw"}},
	}
	plan, err := planHopRoutes(hops, false)
	if err != nil {
		t.Fatal(err)
	}
	c := Config{ListenPort: 1080, After: hops, hopPlan: plan, hopRoutePorts: map[uint8]int{0: 1090, 1: 1091, 2: 1092, 3: 1080}, AppFilterMode: "include", AppFilterApps: []string{"/usr/bin/browser"}, localExitExecutable: "/usr/bin/local-proxy", controlExecutable: "/usr/lib/wayline/wayline-engine"}
	config := tunConfig(c, []string{"198.51.100.53"}, []string{"127.0.0.0/8"}, 1090)
	route := config["route"].(map[string]any)
	if route["final"] != "hop-route-2" {
		t.Fatal("default app did not retain the exclude hop")
	}
	rules := route["rules"].([]any)
	if rules[0].(map[string]any)["outbound"] != "control-direct" || rules[2].(map[string]any)["outbound"] != "raw-vpn" || rules[3].(map[string]any)["invert"] != true {
		t.Fatal("control/provider/global app rules changed precedence")
	}
	var playerRaw, browserFull, rawPartial bool
	for _, entry := range rules {
		rule := entry.(map[string]any)
		if rule["action"] != "route" {
			continue
		}
		paths, _ := rule["process_path_regex"].([]string)
		for _, path := range paths {
			switch strings.TrimPrefix(path, "(?i)") {
			case "^/usr/bin/player$":
				playerRaw = rule["outbound"] == "raw-vpn"
			case "^/usr/bin/browser$":
				browserFull = rule["outbound"] == "company"
			case "^/usr/bin/raw$":
				rawPartial = rule["outbound"] == "hop-route-1"
			}
		}
	}
	if !playerRaw || !browserFull || !rawPartial {
		t.Fatal("individual app chains were not preserved")
	}
	if binary := os.Getenv("WAYLINE_SINGBOX"); binary != "" {
		data, _ := json.Marshal(config)
		file := filepath.Join(t.TempDir(), "partial.json")
		os.WriteFile(file, data, 0600)
		if out, err := exec.Command(binary, "check", "-c", file).CombinedOutput(); err != nil {
			t.Fatalf("partial route helper config invalid: %v %s", err, out)
		}
	}
}
func TestAndroidHopPacketIdentity(t *testing.T) {
	packet := make([]byte, 40)
	packet[0] = 0x45
	packet[9] = 6
	copy(packet[12:16], net.IPv4(10, 77, 0, 2).To4())
	copy(packet[16:20], net.IPv4(203, 0, 113, 1).To4())
	binary.BigEndian.PutUint16(packet[20:], 41000)
	binary.BigEndian.PutUint16(packet[22:], 443)
	packet[33] = 2
	r := &androidHopRoutes{flows: map[hopFlowKey]hopFlowRoute{}, dials: map[uint8]Dial{0: nil, 2: nil}}
	if _, ok := r.packet(packet); ok {
		t.Fatal("unclassified packet bypassed the policy")
	}
	if _, ok := r.packet(append([]byte{0, 1, 7}, packet...)); ok {
		t.Fatal("unconfigured chain accepted")
	}
	if _, ok := r.packet(append([]byte{0, 1, 2}, packet...)); !ok {
		t.Fatal("classified packet rejected")
	}
	id := stack.TransportEndpointID{RemoteAddress: tcpip.AddrFrom4([4]byte{10, 77, 0, 2}), LocalAddress: tcpip.AddrFrom4([4]byte{203, 0, 113, 1}), RemotePort: 41000, LocalPort: 443}
	if mask, ok := r.flow(id, 6); !ok || mask != 2 {
		t.Fatal("flow lost its hop subset")
	}
	packet[33] = 2
	if _, ok := r.packet(append([]byte{0, 1, 0}, packet...)); !ok {
		t.Fatal("raw VPN selection failed")
	}
	if mask, _ := r.flow(id, 6); mask != 0 {
		t.Fatal("new SYN reused stale app policy")
	}
	packet[9] = 17
	if _, ok := r.packet(append([]byte{0, 1, 2}, packet...)); !ok {
		t.Fatal("initial UDP app route was rejected")
	}
	if _, ok := r.packet(append([]byte{0, 1, 0}, packet...)); ok {
		t.Fatal("UDP socket tuple reuse entered another app's old hop route")
	}
}

func TestHopRoutingResourceLimits(t *testing.T) {
	hops := make([]Hop, 8)
	for i := range hops {
		hops[i] = Hop{Type: "xray", AppFilterMode: "include"}
		if i == 7 {
			hops[i].AppFilterMode = "all"
		}
	}
	for app := 1; app <= 30; app++ {
		for bit := 0; bit < 7; bit++ {
			if app&(1<<bit) != 0 {
				hops[bit].AppFilterApps = append(hops[bit].AppFilterApps, fmt.Sprint(app))
			}
		}
	}
	if _, err := planHopRoutes(hops, false); err == nil {
		t.Fatal("unbounded managed Xray stages accepted")
	}
}

func TestManagedHopSubsetsUseTheirOwnVPNPrefixes(t *testing.T) {
	binary := os.Getenv("WAYLINE_XRAY")
	if binary == "" {
		t.Skip("set WAYLINE_XRAY to exercise managed route subsets")
	}
	ctx, cancel := context.WithTimeout(context.Background(), 20*time.Second)
	defer cancel()
	var mu sync.Mutex
	var path []string
	record := func(value string) { mu.Lock(); path = append(path, value); mu.Unlock() }
	echo := func() net.Conn {
		client, server := net.Pipe()
		go func() {
			defer server.Close()
			b := make([]byte, 4)
			if _, err := io.ReadFull(server, b); err == nil {
				server.Write([]byte(strings.ToUpper(string(b))))
			}
		}()
		return client
	}
	two, err := net.Listen("tcp4", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	defer two.Close()
	go (&ProxyServer{dial: func(context.Context, string, string) (net.Conn, error) { return echo(), nil }}).Serve(ctx, two)
	one, err := net.Listen("tcp4", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	defer one.Close()
	go (&ProxyServer{dial: func(ctx context.Context, network, address string) (net.Conn, error) {
		if address == "exit-two.test:2002" {
			record(address)
			return (&net.Dialer{}).DialContext(ctx, network, two.Addr().String())
		}
		if address == "target.test:443" {
			return echo(), nil
		}
		return nil, fmt.Errorf("unexpected nested target %s", address)
	}}).Serve(ctx, one)
	base := Dial(func(ctx context.Context, network, address string) (net.Conn, error) {
		switch address {
		case "exit-one.test:2001":
			record(address)
			return (&net.Dialer{}).DialContext(ctx, network, one.Addr().String())
		case "exit-two.test:2002":
			record(address)
			return (&net.Dialer{}).DialContext(ctx, network, two.Addr().String())
		case "target.test:443":
			return echo(), nil
		}
		return nil, fmt.Errorf("unexpected VPN target %s", address)
	})
	hops := []Hop{}
	for i, host := range []string{"exit-one.test", "exit-two.test"} {
		file := filepath.Join(t.TempDir(), "xray.json")
		data, _ := json.Marshal(map[string]any{"outbounds": []any{map[string]any{"protocol": "socks", "settings": map[string]any{"servers": []any{map[string]any{"address": host, "port": 2001 + i}}}}}})
		if err := os.WriteFile(file, data, 0600); err != nil {
			t.Fatal(err)
		}
		hops = append(hops, Hop{Type: "xray", Xray: &XrayExit{Executable: binary, ConfigFile: file}, AppFilterMode: "include", AppFilterApps: []string{fmt.Sprint(i), "both"}})
	}
	plan, err := planHopRoutes(hops, false)
	if err != nil {
		t.Fatal(err)
	}
	routes, stop, _, err := prepareHopRoutes(ctx, base, (&net.Dialer{}).DialContext, hops, plan, false)
	if err != nil {
		t.Fatal(err)
	}
	defer stop()
	for _, mask := range []uint8{0, 1, 2, 3} {
		mu.Lock()
		path = nil
		mu.Unlock()
		conn, err := routes[mask](ctx, "tcp", "target.test:443")
		if err != nil {
			t.Fatal(err)
		}
		testExchange(t, conn, "ping")
		conn.Close()
		want := []string{}
		if mask&1 != 0 {
			want = append(want, "exit-one.test:2001")
		}
		if mask&2 != 0 {
			want = append(want, "exit-two.test:2002")
		}
		mu.Lock()
		got := append([]string{}, path...)
		mu.Unlock()
		if !reflect.DeepEqual(got, want) {
			t.Fatalf("managed route %d path %v, want %v", mask, got, want)
		}
	}
}
