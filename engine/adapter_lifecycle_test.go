package main

import (
	"context"
	"os"
	"os/exec"
	"strings"
	"testing"
	"time"
)

func TestAdapterHelperFixture(t *testing.T) {
	switch os.Getenv("WAYLINE_ADAPTER_TEST") {
	case "hang":
		time.Sleep(time.Minute)
		os.Exit(0)
	case "fail":
		os.Stderr.WriteString("adapter create: access denied\n")
		os.Exit(3)
	}
}
func TestAdapterTimeoutStopsChildAndAllowsRetry(t *testing.T) {
	cmd := exec.Command(os.Args[0], "-test.run=^TestAdapterHelperFixture$")
	cmd.Env = append(os.Environ(), "WAYLINE_ADAPTER_TEST=hang")
	_, _, e := launchAdapter(context.Background(), cmd, t.TempDir(), 100*time.Millisecond, "fixture")
	if e == nil || !strings.Contains(e.Error(), "timed out") {
		t.Fatal(e)
	}
	if cmd.ProcessState == nil {
		t.Fatal("adapter helper survived timeout")
	}
	second := exec.Command(os.Args[0], "-test.run=^TestAdapterHelperFixture$")
	second.Env = append(os.Environ(), "WAYLINE_ADAPTER_TEST=fail")
	_, _, e = launchAdapter(context.Background(), second, t.TempDir(), 3*time.Second, "fixture")
	if e == nil || !strings.Contains(e.Error(), "access denied") {
		t.Fatal("startup diagnostic lost", e)
	}
}
