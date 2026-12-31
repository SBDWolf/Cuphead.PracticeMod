//go:build !windows

package main

import (
	"os/exec"
	"syscall"
)

func lowerPriority() {
	// Inherited by the encoder. Leave an already lower priority alone.
	if priority, err := syscall.Getpriority(syscall.PRIO_PROCESS, 0); err == nil && priority < 5 {
		_ = syscall.Setpriority(syscall.PRIO_PROCESS, 0, 5)
	}
}

func hideWindow(cmd *exec.Cmd) {}
