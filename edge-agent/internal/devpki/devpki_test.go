package devpki

import (
	"crypto/ecdsa"
	"crypto/x509"
	"encoding/pem"
	"net"
	"os"
	"path/filepath"
	"runtime"
	"testing"
	"time"
)

func parse(t *testing.T, dir, name string) *x509.Certificate {
	t.Helper()
	b, err := os.ReadFile(filepath.Join(dir, name))
	if err != nil {
		t.Fatal(err)
	}
	blk, _ := pem.Decode(b)
	if blk == nil {
		t.Fatalf("%s: no PEM", name)
	}
	c, err := x509.ParseCertificate(blk.Bytes)
	if err != nil {
		t.Fatal(err)
	}
	return c
}

func TestWriteAll(t *testing.T) {
	dir := t.TempDir()
	now := time.Now()
	if err := WriteAll(dir, now); err != nil {
		t.Fatal(err)
	}
	for _, n := range []string{"ca.crt", "ca.key", "gateway.crt", "gateway.key", "agent.crt", "agent.key"} {
		if _, err := os.Stat(filepath.Join(dir, n)); err != nil {
			t.Fatal(err)
		}
	}
	ca := parse(t, dir, "ca.crt")
	pool := x509.NewCertPool()
	pool.AddCert(ca)
	gw := parse(t, dir, "gateway.crt")
	ag := parse(t, dir, "agent.crt")

	cases := []struct {
		name  string
		cert  *x509.Certificate
		usage x509.ExtKeyUsage
		cn    string
	}{
		{"gateway", gw, x509.ExtKeyUsageServerAuth, "gateway"},
		{"agent", ag, x509.ExtKeyUsageClientAuth, "edge-agent"},
	}
	for _, c := range cases {
		t.Run("EKU_"+c.name, func(t *testing.T) {
			if _, err := c.cert.Verify(x509.VerifyOptions{Roots: pool, CurrentTime: now, KeyUsages: []x509.ExtKeyUsage{c.usage}}); err != nil {
				t.Fatal(err)
			}
			if len(c.cert.ExtKeyUsage) != 1 || c.cert.ExtKeyUsage[0] != c.usage {
				t.Fatalf("EKU = %v", c.cert.ExtKeyUsage)
			}
			other := x509.ExtKeyUsageClientAuth
			if c.usage == other {
				other = x509.ExtKeyUsageServerAuth
			}
			if _, err := c.cert.Verify(x509.VerifyOptions{Roots: pool, CurrentTime: now, KeyUsages: []x509.ExtKeyUsage{other}}); err == nil {
				t.Fatal("verified for the wrong usage")
			}
			if c.cert.Subject.CommonName != c.cn {
				t.Fatalf("CN = %q", c.cert.Subject.CommonName)
			}
			if _, ok := c.cert.PublicKey.(*ecdsa.PublicKey); !ok {
				t.Fatal("not ECDSA")
			}
			if !c.cert.NotBefore.Before(now) || c.cert.NotAfter.Sub(c.cert.NotBefore) != 365*24*time.Hour {
				t.Fatalf("validity %v - %v", c.cert.NotBefore, c.cert.NotAfter)
			}
		})
	}

	t.Run("SANs", func(t *testing.T) {
		if len(gw.DNSNames) != 2 || gw.DNSNames[0] != "gateway" || gw.DNSNames[1] != "localhost" {
			t.Fatalf("DNS = %v", gw.DNSNames)
		}
		if len(gw.IPAddresses) != 1 || !gw.IPAddresses[0].Equal(net.ParseIP("127.0.0.1")) {
			t.Fatalf("IPs = %v", gw.IPAddresses)
		}
		if _, err := gw.Verify(x509.VerifyOptions{Roots: pool, CurrentTime: now, DNSName: "localhost"}); err != nil {
			t.Fatal(err)
		}
	})

	t.Run("mode", func(t *testing.T) {
		if runtime.GOOS == "windows" {
			t.Skip("file modes are not meaningful on Windows")
		}
		st, _ := os.Stat(filepath.Join(dir, "agent.key"))
		if st.Mode().Perm() != 0o644 {
			t.Fatalf("mode = %v", st.Mode())
		}
	})
}

func TestOtherCADoesNotVerify(t *testing.T) {
	now := time.Now()
	a, err := NewCA("a", now)
	if err != nil {
		t.Fatal(err)
	}
	b, err := NewCA("b", now)
	if err != nil {
		t.Fatal(err)
	}
	certPEM, _, err := b.Issue("x", []string{"x"}, nil, x509.ExtKeyUsageClientAuth)
	if err != nil {
		t.Fatal(err)
	}
	blk, _ := pem.Decode(certPEM)
	c, err := x509.ParseCertificate(blk.Bytes)
	if err != nil {
		t.Fatal(err)
	}
	pool := x509.NewCertPool()
	if !pool.AppendCertsFromPEM(a.CertPEM()) {
		t.Fatal("bad CA pem")
	}
	if _, err := c.Verify(x509.VerifyOptions{Roots: pool, CurrentTime: now, KeyUsages: []x509.ExtKeyUsage{x509.ExtKeyUsageClientAuth}}); err == nil {
		t.Fatal("cert from another CA verified")
	}
}
