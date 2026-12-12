package main

import (
	"context"
	"crypto/rand"
	"encoding/json"
	"errors"
	"fmt"
	"net"
	"os"
	"os/exec"
	"path/filepath"
	"regexp"
	"runtime"
	"strings"
	"sync"
	"time"
)

func tunConfig(c Config, dns, excluded []string, rawPort int) map[string]any {
	rules := []any{map[string]any{"port": 53, "action": "hijack-dns"}}
	if c.controlExecutable != "" {
		rules = append([]any{map[string]any{"process_path": []string{c.controlExecutable}, "action": "route", "outbound": "control-direct"}}, rules...)
	}

	interfaceName := "Wayline"
	if runtime.GOOS == "windows" && c.TunName != "" {
		interfaceName = c.TunName
	}
	pathPattern := "(?i)^"
	if runtime.GOOS == "linux" {
		interfaceName = "wayline0"
		pathPattern = "^"
	}
	if !c.vpnEnabled() && len(c.Before) > 0 {
		rules = append(rules, map[string]any{"network": "udp", "action": "reject"})
	}
	providerOutbound := "raw-vpn"
	if !c.vpnEnabled() {
		providerOutbound = "control-direct"
	}
	if c.localExitExecutable != "" {
		providerRule := map[string]any{"process_path_regex": []string{pathPattern + regexp.QuoteMeta(c.localExitExecutable) + "$"}, "action": "route", "outbound": providerOutbound}
		if c.vpnEnabled() {
			rules = append(rules, providerRule)
		} else {
			rules = append([]any{providerRule}, rules...)
		}
	}
	if (c.AppFilterMode == "include" || c.AppFilterMode == "exclude") && len(c.AppFilterApps) > 0 {
		paths := make([]string, 0, len(c.AppFilterApps))
		for _, path := range c.AppFilterApps {
			paths = append(paths, pathPattern+regexp.QuoteMeta(path)+"$")
		}
		appDirect := "control-direct"
		if c.domainActive() {
			appDirect = "app-default-direct"
		}
		rule := map[string]any{"process_path_regex": paths, "action": "route", "outbound": appDirect}
		if c.AppFilterMode == "include" {
			rule["invert"] = true
		}
		rules = append(rules, rule)
	}
	rules = append(rules, map[string]any{"network": "udp", "port": 443, "action": "reject"})
	outbounds := []any{map[string]any{"type": "socks", "tag": "company", "server": "127.0.0.1", "server_port": c.ListenPort, "version": "5"}, map[string]any{"type": "socks", "tag": "raw-vpn", "server": "127.0.0.1", "server_port": rawPort, "version": "5"}, map[string]any{"type": "direct", "tag": "control-direct"}}
	final := "company"
	if c.hopPlan != nil {
		tag := func(mask uint8) string {
			if c.domainActive() {
				if mask == c.hopPlan.Full {
					return "company"
				}
				return fmt.Sprintf("hop-route-%d", mask)
			}
			if mask == 0 {
				return "raw-vpn"
			}
			if mask == c.hopPlan.Full {
				return "company"
			}
			return fmt.Sprintf("hop-route-%d", mask)
		}
		final = tag(c.hopPlan.Default)
		for _, mask := range c.hopPlan.Masks {
			if mask != c.hopPlan.Full && (mask != 0 || c.domainActive()) {
				outbounds = append(outbounds, map[string]any{"type": "socks", "tag": tag(mask), "server": "127.0.0.1", "server_port": c.hopRoutePorts[mask], "version": "5"})
			}
			apps := c.hopPlan.Apps[mask]
			if len(apps) == 0 {
				continue
			}
			paths := []string{}
			for _, app := range apps {
				paths = append(paths, pathPattern+regexp.QuoteMeta(app)+"$")
			}
			if mask != 0 {
				rules = append(rules, map[string]any{"process_path_regex": paths, "network": "udp", "action": "reject"})
			}
			rules = append(rules, map[string]any{"process_path_regex": paths, "action": "route", "outbound": tag(mask)})
		}
		if c.hopPlan.Default != 0 {
			rules = append(rules, map[string]any{"network": "udp", "action": "reject"})
		}
	} else if len(c.After) > 0 {
		rules = append(rules, map[string]any{"network": "udp", "action": "reject"})
	}
	result := map[string]any{
		"log":       map[string]any{"level": "info", "timestamp": false},
		"dns":       map[string]any{"servers": []any{map[string]any{"type": "tcp", "tag": "vpn-dns", "server": dns[0], "server_port": 53, "detour": "raw-vpn"}}, "final": "vpn-dns", "strategy": "ipv4_only"},
		"inbounds":  []any{map[string]any{"type": "tun", "tag": "tun-in", "interface_name": interfaceName, "address": []string{"172.31.255.1/30", "fdfe:dcba:9876::1/126"}, "mtu": 1300, "auto_route": true, "strict_route": true, "stack": "gvisor", "route_exclude_address": excluded}},
		"outbounds": outbounds,
		"route":     map[string]any{"rules": rules, "final": final, "auto_detect_interface": true},
	}
	if c.domainActive() {
		filtered := []any{}
		for _, value := range rules {
			rule := value.(map[string]any)
			if rule["network"] == "udp" && rule["action"] == "reject" {
				continue
			}
			filtered = append(filtered, rule)
		}
		route := result["route"].(map[string]any)
		route["rules"] = filtered
		result["outbounds"] = append(outbounds, map[string]any{"type": "socks", "tag": "app-default-direct", "server": "127.0.0.1", "server_port": c.domainDirectPort, "version": "5"})
		// Typed DNS transports dial directly by default. A detour to an empty
		// direct outbound passes `check`, but fails when sing-box starts DNS.
		result["dns"] = map[string]any{"servers": []any{map[string]any{"type": "tcp", "tag": "domain-dns", "server": "127.0.0.1", "server_port": c.domainDNSPort}}, "final": "domain-dns", "strategy": "prefer_ipv4", "disable_cache": true}
	}
	if c.monitorPort > 0 {
		result["experimental"] = map[string]any{"clash_api": map[string]any{"external_controller": fmt.Sprintf("127.0.0.1:%d", c.monitorPort), "secret": c.monitorSecret, "access_control_allow_origin": []string{}}}
		result["route"].(map[string]any)["find_process"] = true
	}
	return result
}

// sing-box owns the temporary adapter/routes. Normal cancellation interrupts it
// first, allowing its deferred network cleanup before any forced termination.
func startTUN(ctx context.Context, c Config, dns []string, rawPort int) (func(), <-chan error, error) {
	if len(dns) == 0 {
		return nil, nil, errors.New("VPN mode requires a gateway DNS server or an IPv4 DNS override")
	}
	executable, e := os.Executable()
	if e != nil {
		return nil, nil, e
	}
	binary := filepath.Join(filepath.Dir(executable), "sing-box.exe")
	c.controlExecutable = executable
	tempRoot := filepath.Dir(executable)
	setupHint := "run the app as Administrator and check for another TUN client"
	if runtime.GOOS == "linux" {
		binary = "/usr/lib/wayline/sing-box"
		tempRoot = ""
		setupHint = "check sudo access, /dev/net/tun and other active TUN clients"
	}
	if _, e = os.Stat(binary); e != nil {
		return nil, nil, fmt.Errorf("sing-box is missing at %s", binary)
	}
	host := c.Gateway
	if !c.vpnEnabled() {
		host = ""
	}
	if len(c.Before) > 0 && c.Before[0].Type != "xray" {
		host = c.Before[0].Host
	}
	var addresses []net.IPAddr
	if host != "" {
		addresses, e = net.DefaultResolver.LookupIPAddr(ctx, host)
	}
	if e != nil {
		return nil, nil, errors.New("cannot resolve outer VPN endpoint before changing routes")
	}
	excluded := []string{"127.0.0.0/8", "::1/128"}
	for _, ip := range addresses {
		bits := "/128"
		if ip.IP.To4() != nil {
			bits = "/32"
		}
		excluded = append(excluded, ip.IP.String()+bits)
	}
	if c.MonitorTraffic == nil || *c.MonitorTraffic {
		c.monitorPort, c.monitorSecret, e = monitorEndpoint()
		if e != nil {
			return nil, nil, e
		}
	}
	if runtime.GOOS == "windows" {
		c.TunName, e = newWindowsAdapterName()
		if e != nil {
			return nil, nil, e
		}
	}
	data, e := json.Marshal(tunConfig(c, dns, excluded, rawPort))
	if e != nil {
		return nil, nil, e
	}
	dir, e := os.MkdirTemp(tempRoot, "tun-session-")
	if e != nil {
		return nil, nil, e
	}
	configPath := filepath.Join(dir, "config.json")
	if e = os.WriteFile(configPath, data, 0600); e != nil {
		os.RemoveAll(dir)
		return nil, nil, e
	}
	cmd := exec.Command(binary, "run", "-c", configPath)
	startupTimeout := 15 * time.Second
	if runtime.GOOS == "linux" && os.Geteuid() != 0 {
		sudoMode := "-n"
		if os.Getenv("WAYLINE_DESKTOP_SESSION") == "1" {
			sudoMode = "-A"
			startupTimeout = 90 * time.Second
		}
		cmd = exec.Command("/usr/bin/sudo", sudoMode, "--", binary, "run", "-c", configPath)
		if sudoMode == "-A" {
			cmd.Env = append(os.Environ(), "SUDO_ASKPASS=/usr/lib/wayline/askpass")
		}
	}
	if runtime.GOOS == "windows" {
		startupTimeout = 45 * time.Second
	}
	emit("status", "Starting device adapter and routes")
	stop, exited, e := launchAdapter(ctx, cmd, dir, startupTimeout, setupHint)
	if e != nil {
		return nil, nil, e
	}
	monitorCtx, cancelMonitor := context.WithCancel(ctx)
	if c.monitorPort > 0 {
		go pollTraffic(monitorCtx, c.monitorPort, c.monitorSecret)
	}
	return func() { cancelMonitor(); stop() }, exited, nil
}

// Own the helper for the full adapter lifetime. A timeout/cancel always tears
// down this child before releasing the VPN slot, without touching other clients.
func launchAdapter(ctx context.Context, cmd *exec.Cmd, dir string, timeout time.Duration, hint string) (func(), <-chan error, error) {
	configureProcess(cmd)
	logs := newStartupLog()
	cmd.Stdout = logs
	cmd.Stderr = logs
	cmd.WaitDelay = 2 * time.Second
	if err := cmd.Start(); err != nil {
		os.RemoveAll(dir)
		return nil, nil, fmt.Errorf("start VPN adapter (%s): %w", hint, err)
	}
	release, err := ownAdapterProcess(cmd)
	if err != nil {
		cmd.Process.Kill()
		cmd.Wait()
		os.RemoveAll(dir)
		return nil, nil, fmt.Errorf("supervise VPN adapter: %w", err)
	}
	done := make(chan struct{})
	exited := make(chan error, 1)
	var exitErr error
	go func() {
		exitErr = cmd.Wait()
		exited <- fmt.Errorf("VPN adapter stopped: %v; %s", exitErr, logs.diagnostic())
		close(done)
	}()
	var once sync.Once
	stop := func() {
		once.Do(func() {
			select {
			case <-done:
			default:
				stopProcess(cmd)
				select {
				case <-done:
				case <-time.After(8 * time.Second):
					cmd.Process.Kill()
					<-done
				}
			}
			release()
			os.RemoveAll(dir)
		})
	}
	timer := time.NewTimer(timeout)
	defer timer.Stop()
	select {
	case <-done:
		stop()
		return nil, nil, fmt.Errorf("VPN adapter setup failed (%s): %v; %s", hint, exitErr, logs.diagnostic())
	case <-ctx.Done():
		stop()
		return nil, nil, ctx.Err()
	case <-logs.ready:
		if ctx.Err() != nil {
			stop()
			return nil, nil, ctx.Err()
		}
	case <-timer.C:
		stop()
		return nil, nil, fmt.Errorf("VPN adapter startup timed out; its helper was stopped. Try Connect again; %s", logs.diagnostic())
	}
	return stop, exited, nil
}

type startupLog struct {
	mu    sync.Mutex
	text  string
	ready chan struct{}
	once  sync.Once
}

func newStartupLog() *startupLog { return &startupLog{ready: make(chan struct{})} }
func (l *startupLog) Write(p []byte) (int, error) {
	l.mu.Lock()
	defer l.mu.Unlock()
	l.text += string(p)
	if strings.Contains(l.text, "sing-box started") {
		l.once.Do(func() { close(l.ready) })
	}
	if len(l.text) > 8192 {
		l.text = l.text[len(l.text)-8192:]
	}
	return len(p), nil
}

func (l *startupLog) diagnostic() string {
	l.mu.Lock()
	defer l.mu.Unlock()
	text := strings.TrimSpace(l.text)
	if text == "" {
		return "the adapter helper produced no startup output"
	}
	lines := strings.Split(text, "\n")
	if len(lines) > 4 {
		lines = lines[len(lines)-4:]
	}
	text = strings.Join(lines, " | ")
	if len(text) > 1200 {
		text = text[len(text)-1200:]
	}
	return text
}

func newWindowsAdapterName() (string, error) {
	var identity [6]byte
	_, e := rand.Read(identity[:])
	return fmt.Sprintf("Wayline-%x", identity[:]), e
}
