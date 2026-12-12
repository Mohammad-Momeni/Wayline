package netstack

import (
	"context"
	"net"
	"os"
	"syscall"
	"testing"
	"time"
)

func TestMonitorTunnelLinuxWaitsForContext(t *testing.T) {
	fds, err := syscall.Socketpair(syscall.AF_UNIX, syscall.SOCK_DGRAM, 0)
	if err != nil {
		t.Fatal(err)
	}
	tunnelFile := os.NewFile(uintptr(fds[0]), "tunnel")
	peer := os.NewFile(uintptr(fds[1]), "peer")
	defer peer.Close()
	tunnel, err := net.FileConn(tunnelFile)
	if err != nil {
		t.Fatal(err)
	}
	if err := tunnelFile.Close(); err != nil {
		t.Fatal(err)
	}
	defer tunnel.Close()

	ctx, cancel := context.WithCancel(context.Background())
	errCh := make(chan error, 1)
	go func() { errCh <- monitorTunnel(ctx, tunnel) }()

	select {
	case err := <-errCh:
		t.Fatalf("monitorTunnel exited before cancellation: %v", err)
	case <-time.After(50 * time.Millisecond):
	}
	cancel()
	select {
	case err := <-errCh:
		if err != context.Canceled {
			t.Fatalf("monitorTunnel error = %v, want context.Canceled", err)
		}
	case <-time.After(2 * time.Second):
		t.Fatal("monitorTunnel did not stop after cancellation")
	}
}

// Metadata wrappers deliberately do not expose SyscallConn. UDP liveness comes
// from I/O and process supervision, never Unix SO_PEERCRED/pidfd.
type wrappedUDP struct{ net.Conn }

func TestMonitorTunnelLinuxAcceptsUDPAndWrappers(t *testing.T) {
	listener, err := net.ListenUDP("udp4", &net.UDPAddr{IP: net.IPv4(127, 0, 0, 1)})
	if err != nil {
		t.Fatal(err)
	}
	defer listener.Close()
	conn, err := net.DialUDP("udp4", nil, listener.LocalAddr().(*net.UDPAddr))
	if err != nil {
		t.Fatal(err)
	}
	defer conn.Close()
	for _, transport := range []net.Conn{conn, wrappedUDP{conn}} {
		ctx, cancel := context.WithCancel(context.Background())
		done := make(chan error, 1)
		go func() { done <- monitorTunnel(ctx, transport) }()
		select {
		case err := <-done:
			t.Fatalf("UDP monitor failed before cancellation: %v", err)
		case <-time.After(30 * time.Millisecond):
		}
		cancel()
		select {
		case err := <-done:
			if err != context.Canceled {
				t.Fatal(err)
			}
		case <-time.After(time.Second):
			t.Fatal("UDP monitor ignored cancellation")
		}
	}
}
