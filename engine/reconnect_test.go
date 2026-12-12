package main

import (
	"bufio"
	"context"
	"errors"
	"io"
	"strings"
	"testing"
	"time"

	"wayline/native"
)

func TestReconnectStopsOnAuthenticationCertificateAndConfigurationErrors(t *testing.T) {
	for _, err := range []error{
		native.ErrAuthentication, native.ErrTunnelDenied,
		&native.CertificateRejected{}, &native.UnsupportedMFA{},
		&native.HTTPError{Status: 403}, permanentError{errors.New("invalid Xray config")},
		context.Canceled,
	} {
		if retryableSessionError(err) {
			t.Fatalf("permanent failure was retryable: %T", err)
		}
	}
	for _, err := range []error{io.EOF, context.DeadlineExceeded, &native.HTTPError{Status: 503}} {
		if !retryableSessionError(err) {
			t.Fatalf("transient failure was not retryable: %T", err)
		}
	}
}

func TestManualDisconnectCancelsWithoutStdinEOF(t *testing.T) {
	input, writer := io.Pipe()
	defer input.Close()
	defer writer.Close()
	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()
	go monitorControl(bufio.NewReaderSize(input, 1024), cancel)
	if _, e := io.WriteString(writer, "{\"command\":\"disconnect\"}\n"); e != nil {
		t.Fatal(e)
	}
	select {
	case <-ctx.Done():
	case <-time.After(time.Second):
		t.Fatal("disconnect waited for pipe EOF")
	}
}
func TestManualStopWinsRetryTimerRace(t *testing.T) {
	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()
	attempts := 0
	config := Config{AutoReconnect: true}
	e := runSessionAttempts(ctx, config, func(context.Context, Config) error { attempts++; return io.EOF }, func(context.Context, time.Duration) error { cancel(); return nil })
	if !errors.Is(e, context.Canceled) || attempts != 1 {
		t.Fatalf("manual stop launched another attempt: %d %v", attempts, e)
	}
}
func TestControlEOFCancelsLegacyController(t *testing.T) {
	ctx, cancel := context.WithCancel(context.Background())
	monitorControl(bufio.NewReader(strings.NewReader("")), cancel)
	if ctx.Err() == nil {
		t.Fatal("legacy EOF did not cancel")
	}
}
