package main

import (
	"context"
	"fmt"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"syscall"
	"time"
	"unsafe"
)

func lock() (func(), error) {
	p, _ := syscall.UTF16PtrFromString("Local\\FraDrive.Desktop.v2")
	h, _, e := syscall.NewLazyDLL("kernel32.dll").NewProc("CreateMutexW").Call(0, 0, uintptr(unsafe.Pointer(p)))
	if h == 0 {
		return nil, e
	}
	closeHandle := func() { syscall.CloseHandle(syscall.Handle(h)) }
	if e == syscall.ERROR_ALREADY_EXISTS {
		closeHandle()
		return nil, e
	}
	return closeHandle, nil
}
func probe(dir string) error {
	ctx, cancel := context.WithTimeout(context.Background(), 30*time.Second)
	defer cancel()
	cmd := exec.CommandContext(ctx, filepath.Join(dir, "FraDrive.exe"), "--update-check")
	cmd.Dir = dir
	return cmd.Run()
}
func run() error {
	exe, e := os.Executable()
	if e != nil {
		return e
	}
	root := filepath.Dir(exe)
	home, e := os.UserCacheDir()
	if e != nil {
		return e
	}
	cache := filepath.Join(home, "FraDrive2", "Cache")
	if len(os.Args) == 2 && os.Args[1] == "--check-cache" {
		return clean(cache)
	}
	if len(os.Args) == 2 && os.Args[1] == "--purge-local-profile" {
		// The uninstaller holds the desktop mutex throughout removal.
		return purgeProfile(home)
	}
	if len(os.Args) == 2 && os.Args[1] == "--auto" {
		return autoExit(root, cache)
	}
	if len(os.Args) != 1 {
		return invalid
	}
	release, e := lock()
	if e != nil {
		return fmt.Errorf("feche o FraDrive antes de atualizar")
	}
	defer release()
	if clean(cache) != nil {
		return fmt.Errorf("cache em uso, desconhecido ou com envio pendente")
	}
	if e = restore(root); e != nil {
		return e
	}
	current, e := os.ReadFile(filepath.Join(root, "current", "version.txt"))
	if e != nil {
		return e
	}
	key, e := productionKey()
	if e != nil {
		return e
	}
	m, b, e := fetchTrack(client(), channel, key, strings.TrimSpace(string(current)), strings.HasPrefix(publicKey, pilotPrefix))
	if e != nil {
		return e
	}
	return apply(root, cache, m.Version, b, probe)
}
func main() {
	if len(os.Args) == 2 && os.Args[1] == "--stable-identity" {
		k, e := productionKey()
		if e != nil || strings.HasPrefix(publicKey, pilotPrefix) {
			os.Exit(2)
		}
		fmt.Printf("%x\n", k)
		return
	}
	if len(os.Args) == 2 && os.Args[1] == "--pilot-identity" {
		k, e := productionKey()
		if e != nil || !strings.HasPrefix(publicKey, pilotPrefix) {
			os.Exit(2)
		}
		fmt.Printf("%s%x\n", pilotPrefix, k)
		return
	}
	if e := run(); e != nil {
		fmt.Fprintln(os.Stderr, e)
		os.Exit(1)
	}
	fmt.Println("Atualização concluída.")
}
