//go:build !windows

package main

import (
	"golang.org/x/sys/unix"
	"os"
)

func lockDomainJournal(f *os.File) (func(), error) {
	if e := unix.Flock(int(f.Fd()), unix.LOCK_EX); e != nil {
		return nil, e
	}
	return func() { unix.Flock(int(f.Fd()), unix.LOCK_UN) }, nil
}
