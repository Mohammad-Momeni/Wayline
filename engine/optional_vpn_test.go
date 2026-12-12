package main

import (
	"bufio"
	"context"
	"encoding/base64"
	"encoding/json"
	"fmt"
	"io"
	"net"
	"net/http"
	"net/http/httptest"
	"net/url"
	"strconv"
	"strings"
	"sync/atomic"
	"testing"
	"time"
)

func boolValue(value bool) *bool { return &value }
func TestOptionalVPNActualProxySessionWithoutCredentials(t *testing.T) {
	for _, variant := range []string{"before", "after", "before-after"} {
		t.Run(variant, func(t *testing.T) {
			seen := make(chan string, 3)
			peer := startTestPeer(t, func(c net.Conn) error {
				reader := bufio.NewReader(c)
				for {
					request, err := http.ReadRequest(reader)
					if err != nil {
						return err
					}
					seen <- request.Host
					io.WriteString(c, "HTTP/1.1 200 Connection established\r\n\r\n")
					if request.Host == "destination.invalid:443" {
						data := make([]byte, 4)
						if _, err = io.ReadFull(reader, data); err != nil {
							return err
						}
						_, err = io.WriteString(c, strings.ToUpper(string(data)))
						return err
					}
				}
			})
			reserve, err := net.Listen("tcp4", "127.0.0.1:0")
			if err != nil {
				t.Fatal(err)
			}
			port := reserve.Addr().(*net.TCPAddr).Port
			reserve.Close()
			// This fixture intentionally accepts one application connection; readiness has its own tests.
			cfg := Config{RouteCheck: boolValue(false), MainVPNEnabled: boolValue(false), Mode: "proxy", ListenPort: port, Gateway: "must-not-be-contacted.invalid"}
			if variant == "after" {
				cfg.After = []Hop{peer.hop("http")}
			} else {
				cfg.Before = []Hop{peer.hop("http")}
			}
			if variant == "before-after" {
				cfg.After = []Hop{{Type: "http", Host: "second-hop.invalid", Port: 8080}}
				// A local provider bypass rule must not bypass the Before chain.
				cfg.localExitExecutable = "synthetic-provider"
			}
			ctx, cancel := context.WithCancel(context.Background())
			defer cancel()
			done := make(chan error, 1)
			go func() { done <- run(ctx, cfg) }()
			var conn net.Conn
			until := time.Now().Add(2 * time.Second)
			for time.Now().Before(until) {
				conn, err = net.DialTimeout("tcp", net.JoinHostPort("127.0.0.1", strconv.Itoa(port)), 100*time.Millisecond)
				if err == nil {
					break
				}
				time.Sleep(10 * time.Millisecond)
			}
			if err != nil {
				cancel()
				t.Fatalf("session did not open proxy: %v", err)
			}
			conn.SetDeadline(time.Now().Add(2 * time.Second))
			fmt.Fprint(conn, "CONNECT destination.invalid:443 HTTP/1.1\r\nHost: destination.invalid:443\r\n\r\n")
			reader := bufio.NewReader(conn)
			response, err := http.ReadResponse(reader, nil)
			if err != nil || response.StatusCode != 200 {
				t.Fatalf("CONNECT failed: %v", err)
			}
			testExchange(t, conn, "ping")
			conn.Close()
			peer.wait(t)
			if variant == "before-after" && <-seen != "second-hop.invalid:8080" {
				t.Fatal("Before/After order changed")
			}
			if <-seen != "destination.invalid:443" {
				t.Fatal("wrong final target")
			}
			cancel()
			select {
			case <-done:
			case <-time.After(time.Second):
				t.Fatal("proxy-only session did not stop")
			}
		})
	}
}
func TestOptionalVPNDefaultsValidationAndTUN(t *testing.T) {
	c := Config{Mode: "proxy", ListenPort: 1080, After: []Hop{{Type: "http", Host: "exit.invalid", Port: 8080}}}
	if c.validate() == nil {
		t.Fatal("legacy profiles stopped requiring VPN credentials")
	}
	c.MainVPNEnabled = boolValue(false)
	if err := c.validate(); err != nil {
		t.Fatal(err)
	}
	c.After = nil
	if c.validate() == nil {
		t.Fatal("empty disabled-VPN chain accepted")
	}
	c.Before = []Hop{{Type: "http", Host: "entry.invalid", Port: 80}}
	c.Mode = "vpn"
	c.localExitExecutable = "external-provider"
	config := tunConfig(c, []string{"1.1.1.1"}, []string{"127.0.0.0/8"}, 1090)
	if config["route"].(map[string]any)["final"] != "company" {
		t.Fatal("full chain not used by TUN")
	}
	rules := config["route"].(map[string]any)["rules"].([]any)
	if rules[0].(map[string]any)["outbound"] != "control-direct" {
		t.Fatal("external provider DNS must bypass the shared resolver to avoid recursion")
	}
	data, _ := json.Marshal(config)
	if !strings.Contains(string(data), `"network":"udp","action":"reject"`) && !strings.Contains(string(data), `"action":"reject","network":"udp"`) {
		t.Fatal("TCP-only Before chain did not reject UDP")
	}
}
func TestSubscriptionListsNamesDedupAndLimits(t *testing.T) {
	link := "vless://00000000-0000-0000-0000-000000000001@example.invalid:443?security=tls&sni=example.invalid#Named%20exit"
	for _, body := range []string{link, link + "\n" + link, base64.StdEncoding.EncodeToString([]byte(link + "\nunsupported://node")), base64.RawURLEncoding.EncodeToString([]byte(link))} {
		result, err := parseLibrary([]byte(body))
		if err != nil || len(result.Nodes) != 1 || result.Nodes[0].Name != "Named exit" {
			t.Fatalf("subscription decode failed: %v %+v", err, result)
		}
		again, _ := parseLibrary([]byte(link))
		if result.Nodes[0].Key != again.Nodes[0].Key {
			t.Fatal("unstable subscription key")
		}
	}
	if _, err := parseLibrary([]byte(strings.Repeat("x", libraryLimit+1))); err == nil {
		t.Fatal("oversize library accepted")
	}
	for _, raw := range []string{"http://example.invalid/sub", "https://user:password@example.invalid/sub", "file:///etc/passwd"} {
		if _, e := subscriptionURL(raw); e == nil {
			t.Fatal("unsafe URL accepted")
		}
	}
}
func TestSubscriptionHTTPFailureIsRedacted(t *testing.T) {
	// A trusted test server uses an injected default transport; production retains
	// certificate verification. Exercise real HTTPS response parsing and limits.
	server := httptest.NewTLSServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) { http.Error(w, "private-provider-error", 403) }))
	defer server.Close()
	previous := http.DefaultTransport
	http.DefaultTransport = server.Client().Transport
	defer func() { http.DefaultTransport = previous }()
	_, err := fetchSubscription(context.Background(), server.URL+"/private-token#name")
	if err == nil || strings.Contains(err.Error(), "private") || !strings.Contains(err.Error(), "403") {
		t.Fatalf("unredacted fetch error: %v", err)
	}
}

func TestSubscriptionUnicodeAndRealityCompatibilityHint(t *testing.T) {
	link := "vless://00000000-0000-0000-0000-000000000001@example.invalid:443?security=reality&sni=example.invalid&pbk=example-test-public-key&fp=chrome&support-x25519mlkem768=true#" + url.PathEscape("نام فارسی 🇮🇷")
	result, err := parseLibrary([]byte(link))
	if err != nil || len(result.Nodes) != 1 || result.Nodes[0].Name != "نام فارسی 🇮🇷" {
		t.Fatalf("REALITY hint/Unicode import: %v %+v", err, result)
	}
}

func TestSubscriptionDownloadExplicitProxyAndDirect(t *testing.T) {
	var destinations atomic.Int32
	server := httptest.NewTLSServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) { destinations.Add(1); fmt.Fprint(w, "subscription-body") }))
	defer server.Close()
	previous := http.DefaultTransport
	http.DefaultTransport = server.Client().Transport
	defer func() { http.DefaultTransport = previous }()
	var throughProxy atomic.Int32
	proxy := startTestProxy(t, func(ctx context.Context, network, address string) (net.Conn, error) {
		throughProxy.Add(1)
		return (&net.Dialer{}).DialContext(ctx, network, address)
	})
	endpoint := "socks5://" + proxy.listener.Addr().String()
	data, err := fetchSubscription(context.Background(), server.URL, endpoint)
	if err != nil || string(data) != "subscription-body" || throughProxy.Load() != 1 {
		t.Fatalf("active proxy download failed: %v", err)
	}
	t.Setenv("HTTPS_PROXY", "http://127.0.0.1:1")
	data, err = fetchSubscription(context.Background(), server.URL, "")
	if err != nil || string(data) != "subscription-body" || throughProxy.Load() != 1 || destinations.Load() != 2 {
		t.Fatalf("direct download inherited a proxy: %v", err)
	}
	proxy.listener.Close()
	_, err = fetchSubscription(context.Background(), server.URL, endpoint)
	if err == nil || destinations.Load() != 2 {
		t.Fatal("failed active download fell back to direct")
	}
}
