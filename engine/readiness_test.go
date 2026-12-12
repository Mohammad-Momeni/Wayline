package main

import (
	"context"
	"encoding/binary"
	"errors"
	"io"
	"net"
	"sync"
	"testing"
	"time"
)

func TestRouteProbeDoesNotReportListenerAsReachable(t *testing.T) {
	for _, valid := range []bool{false, true} {
		dial := func(ctx context.Context, n, address string) (net.Conn, error) {
			if n != "tcp" || address != "192.0.2.53:53" {
				t.Fatal(n, address)
			}
			a, b := net.Pipe()
			go func() {
				defer b.Close()
				var size [2]byte
				if _, e := io.ReadFull(b, size[:]); e != nil {
					return
				}
				q := make([]byte, binary.BigEndian.Uint16(size[:]))
				if _, e := io.ReadFull(b, q); e != nil {
					return
				}
				q[2] |= 128
				if !valid {
					q[0] ^= 1
				}
				b.Write(append(size[:], q...))
			}()
			return a, nil
		}
		ctx, cancel := context.WithTimeout(context.Background(), time.Second)
		e := probeRoute(ctx, dial, "192.0.2.53")
		cancel()
		if (e == nil) != valid {
			t.Fatal(valid, e)
		}
	}
	ctx, cancel := context.WithCancel(context.Background())
	cancel()
	_, e := (&net.Dialer{}).DialContext(ctx, "tcp", "127.0.0.1:1")
	if !errors.Is(e, context.Canceled) {
		t.Fatal(e)
	}
}
func TestParallelRoutesKeepSharedPrefixAndDependencies(t *testing.T) {
	var mu sync.Mutex
	active, maximum := 0, 0
	calls := map[string]int{}
	closed := 0
	base := Dial(func(context.Context, string, string) (net.Conn, error) { return nil, errors.New("base") })
	factory := func(ctx context.Context, upstream, direct Dial, hops []Hop) (Dial, func(), <-chan error, error) {
		name := hops[0].Host
		mu.Lock()
		calls[name]++
		active++
		if active > maximum {
			maximum = active
		}
		mu.Unlock()
		select {
		case <-time.After(40 * time.Millisecond):
		case <-ctx.Done():
		}
		mu.Lock()
		active--
		mu.Unlock()
		if ctx.Err() != nil {
			return nil, nil, nil, ctx.Err()
		}
		dial := func(ctx context.Context, n, a string) (net.Conn, error) {
			_, e := upstream(ctx, n, a)
			return nil, errors.New(e.Error() + "/" + name)
		}
		return dial, func() { mu.Lock(); closed++; mu.Unlock() }, make(chan error), nil
	}
	hops := []Hop{{Host: "one"}, {Host: "two"}, {Host: "three"}}
	plan := &hopRoutePlan{Masks: []uint8{0, 1, 2, 3, 4, 5, 7}, Full: 7}
	routes, stop, _, e := prepareHopRoutesWith(context.Background(), base, base, hops, plan, false, factory)
	if e != nil {
		t.Fatal(e)
	}
	for mask, want := range map[uint8]string{1: "base/one", 2: "base/two", 3: "base/one/two", 7: "base/one/two/three"} {
		_, e := routes[mask](context.Background(), "tcp", "test:1")
		if e.Error() != want {
			t.Fatal(mask, e)
		}
	}
	stop()
	if maximum < 2 || maximum > 4 || calls["one"] != 1 || closed != 6 {
		t.Fatal(maximum, calls, closed)
	}
}
