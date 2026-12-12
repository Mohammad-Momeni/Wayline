package main

import (
	"context"
	"crypto/rand"
	"encoding/binary"
	"errors"
	"io"
	"net"
	"time"
)

// Test only the configured DNS route, never an unrelated speed-test endpoint.
// A response proves that path responds; it is not a universal Internet check.
func probeRoute(ctx context.Context, dial Dial, server string) error {
	conn, e := dial(ctx, "tcp", net.JoinHostPort(server, "53"))
	if e != nil {
		return e
	}
	defer conn.Close()
	stop := context.AfterFunc(ctx, func() { conn.Close() })
	defer stop()
	if deadline, ok := ctx.Deadline(); ok {
		conn.SetDeadline(deadline)
	}
	query := make([]byte, 17)
	if _, e = rand.Read(query[:2]); e != nil {
		return e
	}
	query[2] = 1
	query[5] = 1
	query[14] = 2
	query[16] = 1 // root NS query
	wire := append([]byte{0, 17}, query...)
	for len(wire) > 0 {
		n, e := conn.Write(wire)
		if e != nil {
			return e
		}
		if n == 0 {
			return io.ErrShortWrite
		}
		wire = wire[n:]
	}
	var size [2]byte
	if _, e = io.ReadFull(conn, size[:]); e != nil {
		return e
	}
	n := int(binary.BigEndian.Uint16(size[:]))
	if n < 12 || n > 65535 {
		return errors.New("invalid DNS check response")
	}
	reply := make([]byte, n)
	if _, e = io.ReadFull(conn, reply); e != nil {
		return e
	}
	if reply[0] != query[0] || reply[1] != query[1] || reply[2]&0x80 == 0 {
		return errors.New("invalid DNS check identity")
	}
	if reply[3]&15 != 0 {
		return errors.New("DNS route returned an error")
	}
	return nil
}
func watchRoute(ctx context.Context, dial Dial, server string) {
	previous := ""
	for {
		attempt, cancel := context.WithTimeout(ctx, 2500*time.Millisecond)
		e := probeRoute(attempt, dial, server)
		cancel()
		if ctx.Err() != nil {
			return
		}
		state, message := "ready", "Route responding · DNS path verified"
		if e != nil {
			state = "unverified"
			message = "Tunnel ready · DNS route not verified"
		}
		if state != previous {
			emit("readiness", message, map[string]any{"state": state, "scope": "configured DNS over the selected full chain; other destinations may differ"})
			previous = state
		}
		delay := 30 * time.Second
		if e != nil {
			delay = 5 * time.Second
		}
		timer := time.NewTimer(delay)
		select {
		case <-ctx.Done():
			timer.Stop()
			return
		case <-timer.C:
		}
	}
}
