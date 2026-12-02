package tlsconf

import (
	"crypto/tls"
	"os"
	"path/filepath"
	"testing"
	"time"

	"github.com/DyeAllPies/portfolio/edge-agent/internal/devpki"
)

func TestClient(t *testing.T) {
	dir := t.TempDir()
	if err := devpki.WriteAll(dir, time.Now()); err != nil {
		t.Fatal(err)
	}
	p := func(n string) string { return filepath.Join(dir, n) }
	empty := p("empty.pem")
	if err := os.WriteFile(empty, []byte("not pem"), 0o644); err != nil {
		t.Fatal(err)
	}

	bad := []struct {
		name         string
		ca, crt, key string
	}{
		{"missing CA", p("nope"), p("agent.crt"), p("agent.key")},
		{"CA without certificate", empty, p("agent.crt"), p("agent.key")},
		{"missing cert", p("ca.crt"), p("nope"), p("agent.key")},
		{"missing key", p("ca.crt"), p("agent.crt"), p("nope")},
		{"cert PEM without certificate", p("ca.crt"), empty, p("agent.key")},
	}
	for _, c := range bad {
		t.Run(c.name, func(t *testing.T) {
			if cfg, err := Client(c.ca, c.crt, c.key, "gateway"); err == nil || cfg != nil {
				t.Fatalf("want error, got %v", cfg)
			}
		})
	}

	t.Run("fields", func(t *testing.T) {
		cfg, err := Client(p("ca.crt"), p("agent.crt"), p("agent.key"), "localhost")
		if err != nil {
			t.Fatal(err)
		}
		if cfg.MinVersion != tls.VersionTLS12 {
			t.Fatalf("MinVersion = %x", cfg.MinVersion)
		}
		if cfg.ServerName != "localhost" {
			t.Fatalf("ServerName = %q", cfg.ServerName)
		}
		if len(cfg.Certificates) != 1 {
			t.Fatalf("certs = %d", len(cfg.Certificates))
		}
		if cfg.RootCAs == nil || len(cfg.RootCAs.Subjects()) != 1 { //nolint:staticcheck
			t.Fatal("RootCAs must hold exactly the CA file")
		}
	})
}
