//go:build !windows

package main

import (
	"errors"
	"syscall"
)

func addressInUse(e error) bool { return errors.Is(e, syscall.EADDRINUSE) }
