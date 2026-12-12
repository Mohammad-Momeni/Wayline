package main

import (
	"bufio"
	"context"
	"encoding/json"
	"io"
	"net"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"testing"
	"time"
)

func TestRegexDNSAndTrafficFollowSameDirectRule(t *testing.T) {
	r, rec := domainFixture(t)
	r.config.DomainPolicy = DomainPolicy{Mode: "exclude", Rules: []DomainRule{{Domain: `(?:.*\.)?university\.example`, Regex: true}}}
	if e := r.config.DomainPolicy.validate(); e != nil {
		t.Fatal(e)
	}
	ip := answerIP(t, r, "library.university.example", 1)
	if !rec.contains("direct DNS library.university.example") {
		t.Fatal("regex DNS did not bypass", rec.calls)
	}
	rec.reset()
	conn, e := r.dial(1, false)(context.Background(), "tcp", net.JoinHostPort(ip.String(), "443"))
	if e != nil {
		t.Fatal(e)
	}
	defer conn.Close()
	conn.SetDeadline(time.Now().Add(time.Second))
	conn.Write([]byte("regex"))
	b := make([]byte, 5)
	if _, e = io.ReadFull(conn, b); e != nil || string(b) != "regex" || !rec.contains("direct tcp library.university.example:443") {
		t.Fatal("regex data did not bypass", e, rec.calls)
	}
	rec.reset()
	answerIP(t, r, "other.example", 1)
	if rec.contains("direct DNS other.example") {
		t.Fatal("regex bypassed unrelated shared IP")
	}
}

func TestDomainRegexPoliciesAndPlans(t *testing.T) {
	pattern := `(?:.*\.)?example\.(?:edu|ac)`
	p := DomainPolicy{Mode: "exclude", Rules: []DomainRule{{Domain: pattern, Regex: true}}}
	if e := p.validate(); e != nil {
		t.Fatal(e)
	}
	for _, name := range []string{"example.edu", "LIBRARY.EXAMPLE.EDU", "mail.example.ac"} {
		if p.use(name, true) {
			t.Fatal("missed", name)
		}
	}
	for _, name := range []string{"notexample.edu", "example.edu.evil.invalid", "other.edu"} {
		if !p.use(name, true) {
			t.Fatal("overmatched", name)
		}
	}
	off := false
	p.Rules[0].Enabled = &off
	if p.active() || !p.use("example.edu", true) {
		t.Fatal("disabled regex changed route")
	}
	for _, bad := range []string{"[", `(?=a)a`, `(a)\1`, `(?i)example`, strings.Repeat("a", 1025), `a{1001}`, `نام\.example`} {
		if _, e := compileDomainRegex(bad); e == nil {
			t.Fatal("accepted", bad)
		}
	}
	data, _ := json.Marshal(p)
	var copy DomainPolicy
	if e := json.Unmarshal(data, &copy); e != nil || !copy.Rules[0].Regex || *copy.Rules[0].Enabled {
		t.Fatal("regex persistence", e)
	}
	// Different regexes can overlap at a hostname absent from exact-name probes.
	c := Config{After: []Hop{
		{Type: "http", Host: "proxy.example", Port: 80, DomainPolicy: DomainPolicy{Mode: "exclude", Rules: []DomainRule{{Domain: `.*\.edu`, Regex: true}}}},
		{Type: "http", Host: "proxy.example", Port: 80, DomainPolicy: DomainPolicy{Mode: "include", Rules: []DomainRule{{Domain: `library\..*`, Regex: true}}}},
	}}
	plan, e := planProfileHopRoutes(c.After, "all", nil, false)
	if e != nil {
		t.Fatal(e)
	}
	if e = addDomainRoutes(c, plan); e != nil {
		t.Fatal(e)
	}
	found := map[uint8]bool{}
	for _, m := range plan.Masks {
		found[m] = true
	}
	for _, name := range []string{"library.university.edu", "mail.university.edu", "library.example.com", "other.example.com"} {
		m := c.domainMask(name, plan.Default)
		if !found[m] {
			t.Fatalf("missing route %d for %s", m, name)
		}
	}
}

// `sing-box check` does not start DNS transports. Exercise real service startup
// with only the TUN inbound replaced by an unprivileged loopback listener.
func TestDomainDNSRuntimeStartup(t *testing.T) {
	binary := os.Getenv("WAYLINE_SINGBOX")
	if binary == "" {
		t.Skip("set WAYLINE_SINGBOX")
	}
	for _, legacy := range []bool{true, false} {
		name := "fixed"
		if legacy {
			name = "reproduces_empty_direct_detour"
		}
		t.Run(name, func(t *testing.T) {
			c := Config{ListenPort: 1080, domainDNSPort: 1095, domainDirectPort: 1096, DomainPolicy: DomainPolicy{Mode: "exclude", Rules: []DomainRule{{Domain: "example.edu"}}}}
			config := tunConfig(c, []string{"192.0.2.53"}, nil, 1090)
			config["inbounds"] = []any{map[string]any{"type": "mixed", "tag": "test-in", "listen": "127.0.0.1", "listen_port": 0}}
			server := config["dns"].(map[string]any)["servers"].([]any)[0].(map[string]any)
			if legacy {
				server["detour"] = "control-direct"
			} else if _, ok := server["detour"]; ok {
				t.Fatal("local DNS must dial directly")
			}
			path := filepath.Join(t.TempDir(), "config.json")
			data, _ := json.Marshal(config)
			if e := os.WriteFile(path, data, 0600); e != nil {
				t.Fatal(e)
			}
			ctx, cancel := context.WithTimeout(context.Background(), 8*time.Second)
			defer cancel()
			cmd := exec.CommandContext(ctx, binary, "run", "-c", path)
			configureProcess(cmd)
			pipe, e := cmd.StdoutPipe()
			if e != nil {
				t.Fatal(e)
			}
			cmd.Stderr = cmd.Stdout
			if e = cmd.Start(); e != nil {
				t.Fatal(e)
			}
			output := ""
			started := false
			scanner := bufio.NewScanner(pipe)
			for scanner.Scan() {
				line := scanner.Text()
				output += line + "\n"
				if strings.Contains(line, "sing-box started") {
					started = true
					break
				}
			}
			cancel()
			cmd.Wait()
			if legacy {
				if started || !strings.Contains(output, "detour to an empty direct outbound") {
					t.Fatal("did not reproduce original failure", output)
				}
			} else if !started {
				t.Fatal("DNS runtime did not start", output)
			}
		})
	}
}
