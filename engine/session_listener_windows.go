package main

import (
	"errors"
	"syscall"
)

func addressInUse(e error) bool { return errors.Is(e, syscall.Errno(10048)) }
