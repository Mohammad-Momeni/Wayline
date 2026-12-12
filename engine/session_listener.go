package main

import (
	"fmt"
	"net"
)

// Bind first, then report the OS-assigned endpoint. Never change a saved profile port.
func listenProfileProxy(preferred int) (net.Listener, error) {
	l, e := net.Listen("tcp4", fmt.Sprintf("127.0.0.1:%d", preferred))
	if e == nil {
		return l, nil
	}
	// Only address-in-use is a reason to choose another port.
	if !addressInUse(e) {
		return nil, e
	}
	return net.Listen("tcp4", "127.0.0.1:0")
}

// The unadvertised listener is still needed for TUN routing and connected imports.
func listenSessionProxy(c Config) (net.Listener, int, error) {
	if c.Mode == "vpn" && c.VPNProxyEnabled != nil && !*c.VPNProxyEnabled {
		l, e := net.Listen("tcp4", "127.0.0.1:0")
		return l, 0, e
	}
	l, e := listenProfileProxy(c.ListenPort)
	if e != nil {
		return nil, 0, e
	}
	return l, l.Addr().(*net.TCPAddr).Port, nil
}
