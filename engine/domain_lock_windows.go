package main

import (
	"golang.org/x/sys/windows"
	"os"
)

func lockDomainJournal(f *os.File) (func(), error) {
	o := new(windows.Overlapped)
	if e := windows.LockFileEx(windows.Handle(f.Fd()), windows.LOCKFILE_EXCLUSIVE_LOCK, 0, 1, 0, o); e != nil {
		return nil, e
	}
	return func() { windows.UnlockFileEx(windows.Handle(f.Fd()), 0, 1, 0, o) }, nil
}
