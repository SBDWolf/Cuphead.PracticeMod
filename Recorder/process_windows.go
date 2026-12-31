package main

import (
	"os/exec"
	"syscall"
)

func hideWindow(cmd *exec.Cmd) {
	// CREATE_NO_WINDOW | BELOW_NORMAL_PRIORITY_CLASS
	cmd.SysProcAttr = &syscall.SysProcAttr{HideWindow: true, CreationFlags: 0x08004000}
}

func lowerPriority() {
	process, err := syscall.GetCurrentProcess()
	if err == nil {
		syscall.NewLazyDLL("kernel32.dll").NewProc("SetPriorityClass").Call(uintptr(process), 0x4000)
	}
}
