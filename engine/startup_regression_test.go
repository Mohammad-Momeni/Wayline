package main

import (
	"context"
	"errors"
	"io"
	"net"
	"regexp"
	"testing"
	"time"
)

func TestXrayListenerAllowsDelayedLocalAuthentication(t *testing.T) {
	listener, e := net.Listen("tcp4", "127.0.0.1:0")
	if e != nil {
		t.Fatal(e)
	}
	defer listener.Close()
	done := make(chan struct{})
	go func() {
		defer close(done)
		c, e := listener.Accept()
		if e != nil {
			return
		}
		defer c.Close()
		c.SetDeadline(time.Now().Add(3 * time.Second))
		var hello [3]byte
		if _, e = io.ReadFull(c, hello[:]); e != nil {
			return
		}
		time.Sleep(350 * time.Millisecond)
		c.Write([]byte{5, 2})
		var auth [2]byte
		if _, e = io.ReadFull(c, auth[:]); e != nil {
			return
		}
		name := make([]byte, int(auth[1])+1)
		if _, e = io.ReadFull(c, name); e != nil {
			return
		}
		secret := make([]byte, int(name[len(name)-1]))
		if _, e = io.ReadFull(c, secret); e != nil {
			return
		}
		c.Write([]byte{1, 0})
	}()
	hop := Hop{Host: "127.0.0.1", Port: listener.Addr().(*net.TCPAddr).Port, Username: "test", Password: "test"}
	if e = waitXrayListener(context.Background(), hop, make(chan error), 3*time.Second); e != nil {
		t.Fatal(e)
	}
	<-done
}
func TestXrayListenerCancellationInterruptsAuthentication(t *testing.T) {
	listener, e := net.Listen("tcp4", "127.0.0.1:0")
	if e != nil {
		t.Fatal(e)
	}
	defer listener.Close()
	done := make(chan struct{})
	go func() {
		defer close(done)
		c, e := listener.Accept()
		if e == nil {
			defer c.Close()
			io.Copy(io.Discard, c)
		}
	}()
	ctx, cancel := context.WithTimeout(context.Background(), 70*time.Millisecond)
	defer cancel()
	started := time.Now()
	hop := Hop{Host: "127.0.0.1", Port: listener.Addr().(*net.TCPAddr).Port}
	e = waitXrayListener(ctx, hop, make(chan error), 3*time.Second)
	if !errors.Is(e, context.DeadlineExceeded) || time.Since(started) > time.Second {
		t.Fatal(e, time.Since(started))
	}
	<-done
	if !retryableSessionError(errXrayStartupTimeout) {
		t.Fatal("cold core startup was treated as invalid configuration")
	}
}
func TestWindowsAdapterIdentityNeverReusesPreviousAttempt(t *testing.T) {
	seen := map[string]bool{}
	for i := 0; i < 100; i++ {
		name, e := newWindowsAdapterName()
		if e != nil || seen[name] || !regexp.MustCompile(`^Wayline-[0-9a-f]{12}$`).MatchString(name) {
			t.Fatal(name, e)
		}
		seen[name] = true
	}
	c := Config{ListenPort: 1080, TunName: "Wayline-012345abcdef"}
	config := tunConfig(c, []string{"192.0.2.53"}, nil, 1081)
	if name := config["inbounds"].([]any)[0].(map[string]any)["interface_name"]; name != "Wayline-012345abcdef" && name != "wayline0" {
		t.Fatal(name)
	}
}

func TestParallelRouteCleanupPreservesRetryableStartupFailure(t *testing.T) {
	base := Dial(func(context.Context, string, string) (net.Conn, error) { return nil, errors.New("unused") })
	factory := func(ctx context.Context, upstream, direct Dial, hops []Hop) (Dial, func(), <-chan error, error) {
		if hops[0].Host == "cold" {
			time.Sleep(20 * time.Millisecond)
			return nil, nil, nil, errXrayStartupTimeout
		}
		<-ctx.Done()
		return nil, nil, nil, ctx.Err()
	}
	ctx, cancel := context.WithTimeout(context.Background(), time.Second)
	defer cancel()
	_, _, _, err := prepareHopRoutesWith(ctx, base, base, []Hop{{Host: "waiting"}, {Host: "cold"}}, &hopRoutePlan{Masks: []uint8{0, 1, 2}, Full: 3}, false, factory)
	if !errors.Is(err, errXrayStartupTimeout) || !retryableSessionError(err) {
		t.Fatalf("cleanup hid the retryable cause: %v", err)
	}
}
