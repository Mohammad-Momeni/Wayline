package main

import (
	"context"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net"
	"net/http"
	"net/url"
	"strconv"
	"strings"
	"time"
)

const libraryLimit = 4 << 20

type libraryNode struct {
	Key    string          `json:"key"`
	Name   string          `json:"name"`
	Config json.RawMessage `json:"config"`
}
type libraryResult struct {
	Nodes    []libraryNode `json:"nodes"`
	Skipped  int           `json:"skipped"`
	Warnings []string      `json:"warnings,omitempty"`
}

func subscriptionURL(raw string) (*url.URL, error) {
	u, e := url.Parse(strings.TrimSpace(raw))
	if e != nil || u.Scheme != "https" || u.Hostname() == "" || u.User != nil {
		return nil, errors.New("use an HTTPS subscription URL without embedded HTTP credentials")
	}
	u.Fragment = ""
	return u, nil
}
func fetchSubscription(ctx context.Context, raw string, proxies ...string) ([]byte, error) {
	u, e := subscriptionURL(raw)
	if e != nil {
		return nil, e
	}
	transport := http.DefaultTransport.(*http.Transport).Clone()
	transport.Proxy = nil // Direct is explicit; never inherit HTTP_PROXY variables.
	if len(proxies) > 0 && proxies[0] != "" {
		endpoint, e := url.Parse(proxies[0])
		if e != nil || endpoint.Scheme != "socks5" || endpoint.Hostname() != "127.0.0.1" || endpoint.User != nil {
			return nil, errors.New("active download proxy must be a local SOCKS5 listener")
		}
		port, e := strconv.Atoi(endpoint.Port())
		if e != nil || port < 1024 || port > 65535 {
			return nil, errors.New("invalid active download proxy port")
		}
		transport.DialContext = chain((&net.Dialer{Timeout: 15 * time.Second}).DialContext, []Hop{{Type: "socks5", Host: "127.0.0.1", Port: port}})
	}
	defer transport.CloseIdleConnections()
	client := &http.Client{Transport: transport, Timeout: 25 * time.Second, CheckRedirect: func(req *http.Request, via []*http.Request) error {
		if len(via) >= 4 || req.URL.Scheme != "https" || req.URL.User != nil {
			return errors.New("subscription redirect rejected")
		}
		return nil
	}}
	request, e := http.NewRequestWithContext(ctx, "GET", u.String(), nil)
	if e != nil {
		return nil, errors.New("invalid subscription request")
	}
	request.Header.Set("User-Agent", "v2rayN/7.0 Wayline/0.7.1")
	response, e := client.Do(request)
	// Never include a URL/token, request body or provider response in diagnostics.
	if e != nil {
		return nil, errors.New("subscription download failed; check connectivity and HTTPS certificate")
	}
	defer response.Body.Close()
	if response.StatusCode != 200 {
		return nil, fmt.Errorf("subscription server returned HTTP %d", response.StatusCode)
	}
	data, e := io.ReadAll(io.LimitReader(response.Body, libraryLimit+1))
	if e != nil || len(data) > libraryLimit {
		return nil, errors.New("subscription download incomplete or larger than 4 MiB")
	}
	return data, nil
}
func parseLibrary(data []byte) (libraryResult, error) {
	result := libraryResult{Nodes: []libraryNode{}}
	if len(data) > libraryLimit {
		return result, errors.New("subscription exceeds 4 MiB")
	}
	text := strings.TrimSpace(strings.TrimPrefix(string(data), "\ufeff"))
	// Standard subscriptions wrap a newline-separated list in Base64. Plain
	// lists, a single share link and Xray JSON are accepted as well.
	if !strings.Contains(text, "://") && !strings.HasPrefix(text, "{") && !strings.HasPrefix(text, "[") {
		compact := strings.Join(strings.Fields(text), "")
		decoded, e := decodeShare(compact)
		if e != nil {
			return result, errors.New("unsupported subscription encoding")
		}
		text = strings.TrimSpace(string(decoded))
	}
	var candidates []string
	if strings.HasPrefix(text, "[") {
		var entries []json.RawMessage
		if json.Unmarshal([]byte(text), &entries) != nil {
			return result, errors.New("invalid subscription JSON list")
		}
		for _, entry := range entries {
			candidates = append(candidates, string(entry))
		}
	} else if strings.HasPrefix(text, "{") {
		candidates = []string{text}
	} else {
		candidates = strings.Split(text, "\n")
	}
	if len(candidates) > 2048 {
		return result, errors.New("subscription has too many entries")
	}
	seen := map[string]bool{}
	total := 0
	for position, candidate := range candidates {
		candidate = strings.TrimSpace(candidate)
		if candidate == "" || strings.HasPrefix(candidate, "#") {
			continue
		}
		canonical, e := importXray([]byte(candidate))
		if e != nil {
			result.Skipped++
			if len(result.Warnings) < 16 {
				result.Warnings = append(result.Warnings, fmt.Sprintf("Entry %d: %s", position+1, e.Error()))
			}
			continue
		}
		sum := sha256.Sum256(canonical)
		key := hex.EncodeToString(sum[:])
		if seen[key] {
			continue
		}
		seen[key] = true
		var config struct {
			Name string `json:"remarks"`
		}
		json.Unmarshal(canonical, &config)
		name := strings.TrimSpace(config.Name)
		if name == "" {
			name = fmt.Sprintf("Xray %d", len(result.Nodes)+1)
		}
		if len([]rune(name)) > 200 {
			name = string([]rune(name)[:200])
		}
		total += len(canonical)
		if len(result.Nodes) >= 512 || total > 3<<20 {
			return result, errors.New("subscription exceeds 512 nodes or 3 MiB of imported configurations")
		}
		result.Nodes = append(result.Nodes, libraryNode{key, name, canonical})
	}
	if len(result.Nodes) == 0 {
		return result, errors.New("no supported nodes; use VMess, VLESS, Trojan, Shadowsocks or Xray JSON (Clash YAML and other protocols are unsupported)")
	}
	return result, nil
}
func importLibraryCommand(ctx context.Context, data []byte) (libraryResult, error) {
	var request struct {
		Text  string `json:"text"`
		URL   string `json:"url"`
		Proxy string `json:"proxy"`
	}
	if json.Unmarshal(data, &request) != nil {
		return libraryResult{}, errors.New("invalid library request")
	}
	if request.URL != "" {
		body, e := fetchSubscription(ctx, request.URL, request.Proxy)
		if e != nil {
			return libraryResult{}, e
		}
		return parseLibrary(body)
	}
	return parseLibrary([]byte(request.Text))
}
