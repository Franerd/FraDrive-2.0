// Offline tool. Never include a signing key in the release.
package main

import (
	"crypto/ed25519"
	"crypto/sha256"
	"crypto/x509"
	"encoding/json"
	"encoding/pem"
	"fmt"
	"io"
	"os"
	"strconv"
	"strings"
)

func must(e error) {
	if e != nil {
		panic(e)
	}
}
func main() {
	pilot := len(os.Args) == 4 && os.Args[3] == "--pilot"
	if len(os.Args) != 3 && !pilot {
		panic("sign VERSION PRIVATE_KEY_PATH [--pilot]")
	}
	v := os.Args[1]
	fields := strings.Split(v, ".")
	if len(fields) != 4 {
		panic("invalid version")
	}
	for _, part := range fields {
		n, e := strconv.ParseUint(part, 10, 16)
		if e != nil || strconv.FormatUint(n, 10) != part {
			panic("invalid version")
		}
	}
	data, e := os.ReadFile(os.Args[2])
	must(e)
	block, _ := pem.Decode(data)
	if block == nil || block.Type != "PRIVATE KEY" {
		panic("expected PKCS8 PEM")
	}
	raw, e := x509.ParsePKCS8PrivateKey(block.Bytes)
	must(e)
	k, ok := raw.(ed25519.PrivateKey)
	if !ok {
		panic("expected Ed25519")
	}
	file, e := os.Open("FraDrive-win-x64.zip")
	must(e)
	defer file.Close()
	h := sha256.New()
	size, e := io.Copy(h, file)
	must(e)
	if size == 0 || size > 512<<20 {
		panic("invalid package size")
	}
	scope := ""
	if pilot {
		scope = "pilot"
	}
	b, e := json.Marshal(struct {
		Version, SHA256 string
		Channel         string `json:",omitempty"`
	}{v, fmt.Sprintf("%x", h.Sum(nil)), scope})
	must(e)
	sig := ed25519.Sign(k, b)
	must(os.WriteFile("manifest.json", b, 0600))
	must(os.WriteFile("manifest.json.sig", sig, 0600))
	fmt.Printf("Public key: %x\n", []byte(k.Public().(ed25519.PublicKey)))
}
