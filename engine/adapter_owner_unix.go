//go:build !windows

package main

import "os/exec"

func ownAdapterProcess(cmd *exec.Cmd) (func(), error) { return func() {}, nil }
