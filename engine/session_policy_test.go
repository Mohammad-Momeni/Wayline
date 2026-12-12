package main

import (
	"net"
	"testing"
)

func TestConcurrentProxyPortAssignment(t *testing.T) {
	a, e := listenProfileProxy(0)
	if e != nil {
		t.Fatal(e)
	}
	defer a.Close()
	port := a.Addr().(*net.TCPAddr).Port
	b, e := listenProfileProxy(port)
	if e != nil {
		t.Fatal(e)
	}
	defer b.Close()
	if b.Addr().(*net.TCPAddr).Port == port {
		t.Fatal("shared listener")
	}
}
func TestProfileAfterPolicyIntersectsHopPolicies(t *testing.T) {
	hops := []Hop{{AppFilterMode: "all"}, {AppFilterMode: "exclude", AppFilterApps: []string{"player"}}}
	for _, tc := range []struct {
		mode string
		apps []string
		def  uint8
		want map[uint8]string
	}{{"all", nil, 3, map[uint8]string{1: "player"}}, {"include", []string{"player"}, 0, map[uint8]string{1: "player"}}, {"exclude", []string{"player"}, 3, map[uint8]string{0: "player"}}} {
		p, e := planProfileHopRoutes(hops, tc.mode, tc.apps, false)
		if e != nil {
			t.Fatal(e)
		}
		if p.Default != tc.def || p.Full != 3 {
			t.Fatal(p)
		}
		for mask, name := range tc.want {
			found := false
			for _, v := range p.Apps[mask] {
				if v == name {
					found = true
				}
			}
			if !found {
				t.Fatal(tc, p)
			}
		}
	}
}

func TestDeviceModeOwnershipIsExclusiveAndReleased(t *testing.T) {
	unlock, e := lockDeviceMode()
	if e != nil {
		t.Fatal(e)
	}
	second, e := lockDeviceMode()
	if e == nil {
		second()
		unlock()
		t.Fatal("second device VPN accepted")
	}
	unlock()
	final, e := lockDeviceMode()
	if e != nil {
		t.Fatal(e)
	}
	final()
}

func TestVPNProxyToggleAndPreferredPort(t *testing.T) {
	holder, e := listenProfileProxy(0)
	if e != nil {
		t.Fatal(e)
	}
	defer holder.Close()
	preferred := holder.Addr().(*net.TCPAddr).Port
	off := false
	l, public, e := listenSessionProxy(Config{Mode: "vpn", ListenPort: preferred, VPNProxyEnabled: &off})
	if e != nil {
		t.Fatal(e)
	}
	defer l.Close()
	if public != 0 || l.Addr().(*net.TCPAddr).Port == preferred {
		t.Fatal("disabled VPN proxy exposed preferred port")
	}
	second, public, e := listenSessionProxy(Config{Mode: "proxy", ListenPort: preferred, VPNProxyEnabled: &off})
	if e != nil {
		t.Fatal(e)
	}
	defer second.Close()
	if public == 0 || public == preferred {
		t.Fatal("proxy mode did not allocate a public free port")
	}
}
