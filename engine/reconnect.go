package main

import (
	"context"
	"errors"
	"fmt"
	"runtime"
	"time"

	"wayline/native"
)

type permanentError struct{ error }

func (e permanentError) Unwrap() error { return e.error }

func retryableSessionError(err error) bool {
	var permanent permanentError
	var certificate *native.CertificateRejected
	var mfa *native.UnsupportedMFA
	var httpError *native.HTTPError
	if errors.As(err, &permanent) || errors.As(err, &certificate) || errors.As(err, &mfa) ||
		errors.Is(err, native.ErrAuthentication) || errors.Is(err, native.ErrTunnelDenied) {
		return false
	}
	if errors.As(err, &httpError) && httpError.Status >= 400 && httpError.Status < 500 {
		return false
	}
	return !errors.Is(err, context.Canceled)
}

func runSession(ctx context.Context, config Config) error {
	if ctx.Err() != nil {
		return ctx.Err()
	}
	if err := config.validate(); err != nil {
		return permanentError{err}
	}
	if config.Mode == "vpn" && runtime.GOOS != "android" {
		unlock, err := lockDeviceMode()
		if err != nil {
			return permanentError{err}
		}
		defer unlock()
	}
	return runSessionAttempts(ctx, config, run, waitSessionRetry)
}
func waitSessionRetry(ctx context.Context, delay time.Duration) error {
	timer := time.NewTimer(delay)
	defer timer.Stop()
	select {
	case <-ctx.Done():
		return ctx.Err()
	case <-timer.C:
		return nil
	}
}
func runSessionAttempts(ctx context.Context, config Config, attempt func(context.Context, Config) error, wait func(context.Context, time.Duration) error) error {
	delay := 2 * time.Second
	for {
		if ctx.Err() != nil {
			return ctx.Err()
		}
		started := time.Now()
		err := attempt(ctx, config)
		if ctx.Err() != nil {
			return ctx.Err()
		}
		if err == nil || !config.AutoReconnect || !retryableSessionError(err) {
			return err
		}
		if time.Since(started) >= time.Minute {
			delay = 2 * time.Second
		}
		emit("retry", fmt.Sprintf("Connection lost (%v). Reconnecting", err), map[string]any{"retryInSeconds": int(delay.Seconds())})
		if e := wait(ctx, delay); e != nil {
			return e
		}
		if delay < 30*time.Second {
			delay = min(delay*2, 30*time.Second)
		}
	}
}
