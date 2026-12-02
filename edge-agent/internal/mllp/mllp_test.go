package mllp

import (
	"bufio"
	"bytes"
	"context"
	"io"
	"net"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"github.com/DyeAllPies/portfolio/edge-agent/internal/spool"
)

const sample = "MSH|^~\\&|SYNTHLAB|SYNTH-HOSP|LABGATEWAY|DEMO|20261130143000-0300||ORU^R01^ORU_R01|MSG00001|P|2.5.1^MPID\rPID|1||SYN000123\r"

func frame(s string) []byte { return append(append([]byte{0x0B}, s...), 0x1C, 0x0D) }

func TestReadFrame(t *testing.T) {
	rows := []struct {
		name    string
		in      []byte
		max     int
		want    string
		wantErr bool
	}{
		{"ok", frame("abc"), 100, "abc", false},
		{"keeps CRs", frame("a\rb\r"), 100, "a\rb\r", false},
		{"empty payload", frame(""), 100, "", false},
		{"exactly max", frame("abcd"), 4, "abcd", false},
		{"over max", frame("abcde"), 4, "", true},
		{"no start byte", []byte("abc\x1c\r"), 100, "", true},
		{"empty input", nil, 100, "", true},
		{"EOF inside frame", []byte("\x0babc"), 100, "", true},
		{"EOF after end byte", []byte("\x0babc\x1c"), 100, "", true},
		{"bad terminator", []byte("\x0babc\x1cX"), 100, "", true},
	}
	for _, r := range rows {
		t.Run(r.name, func(t *testing.T) {
			got, err := ReadFrame(bufio.NewReader(bytes.NewReader(r.in)), r.max)
			if (err != nil) != r.wantErr {
				t.Fatalf("err = %v, wantErr %v", err, r.wantErr)
			}
			if err == nil && string(got) != r.want {
				t.Fatalf("got %q, want %q", got, r.want)
			}
		})
	}
}

func TestReadFrameTwoInARow(t *testing.T) {
	r := bufio.NewReader(bytes.NewReader(append(frame("one"), frame("two")...)))
	a, _ := ReadFrame(r, 10)
	b, _ := ReadFrame(r, 10)
	if string(a) != "one" || string(b) != "two" {
		t.Fatalf("%q %q", a, b)
	}
	if _, err := ReadFrame(r, 10); err != io.EOF {
		t.Fatalf("err = %v, want io.EOF", err)
	}
}

func fixedClock(t *testing.T) {
	old := now
	now = func() time.Time { return time.Date(2026, 11, 30, 17, 30, 0, 0, time.UTC) }
	t.Cleanup(func() { now = old })
}

func TestAck(t *testing.T) {
	fixedClock(t)
	rows := []struct {
		name, msg, code, want string
	}{
		{"sample", sample, "AA",
			"MSH|^~\\&|LABGATEWAY|DEMO|SYNTHLAB|SYNTH-HOSP|20261130173000||ACK^R01^ACK|ACK20261130173000|P|2.5.1\rMSA|AA|MSG00001\r"},
		{"ORM event", "MSH|^~\\&|A|B|C|D|2026||ORM^O01|X9|P|2.3\rPID|1\r", "AE",
			"MSH|^~\\&|C|D|A|B|20261130173000||ACK^O01^ACK|ACK20261130173000|P|2.3\rMSA|AE|X9\r"},
		{"no MSH-10", "MSH|^~\\&|A|B|C|D|2026||ORU^R01\r", "AA",
			"MSH|^~\\&|C|D|A|B|20261130173000||ACK^R01^ACK|ACK20261130173000|P|2.5.1\rMSA|AA|\r"},
		{"garbage", "hello world", "AE",
			"MSH|^~\\&|||||20261130173000||ACK^R01^ACK|ACK20261130173000|P|2.5.1\rMSA|AE|\r"},
		{"empty", "", "AE",
			"MSH|^~\\&|||||20261130173000||ACK^R01^ACK|ACK20261130173000|P|2.5.1\rMSA|AE|\r"},
		{"MSH-9 without event", "MSH|^~\\&|A|B|C|D|2026||ORU|Z1|P\r", "AA",
			"MSH|^~\\&|C|D|A|B|20261130173000||ACK^R01^ACK|ACK20261130173000|P|2.5.1\rMSA|AA|Z1\r"},
	}
	for _, r := range rows {
		t.Run(r.name, func(t *testing.T) {
			got := Ack([]byte(r.msg), r.code)
			if got[0] != 0x0B || got[len(got)-2] != 0x1C || got[len(got)-1] != 0x0D {
				t.Fatalf("not framed: %q", got)
			}
			body := string(got[1 : len(got)-2])
			if body != r.want {
				t.Fatalf("got  %q\nwant %q", body, r.want)
			}
			if !strings.HasSuffix(body, "\r") {
				t.Fatal("last segment not CR-terminated")
			}
		})
	}
}

func readAck(t *testing.T, r io.Reader) string {
	t.Helper()
	b, err := ReadFrame(bufio.NewReader(r), MaxFrame)
	if err != nil {
		t.Fatal(err)
	}
	return string(b)
}

func TestHandleStoresThenAcksAA(t *testing.T) {
	sp, _ := spool.Open(t.TempDir())
	srv, cli := net.Pipe()
	done := make(chan struct{})
	go func() { handle(srv, sp, nil); close(done) }()

	go cli.Write(frame(sample))
	ack := readAck(t, cli)
	if !strings.Contains(ack, "MSA|AA|MSG00001\r") {
		t.Fatalf("ack = %q", ack)
	}
	names, _ := sp.Pending()
	if len(names) != 1 {
		t.Fatalf("pending = %v", names)
	}
	got, _ := sp.Read(names[0])
	if string(got) != sample {
		t.Fatalf("spooled %q", got)
	}
	cli.Close()
	<-done
}

func TestHandleSpoolFailureAcksAE(t *testing.T) {
	dir := t.TempDir()
	sp, _ := spool.Open(dir)
	if err := os.RemoveAll(filepath.Join(dir, "tmp")); err != nil {
		t.Fatal(err)
	}
	if err := os.RemoveAll(filepath.Join(dir, "pending")); err != nil {
		t.Fatal(err)
	}
	srv, cli := net.Pipe()
	done := make(chan struct{})
	go func() { handle(srv, sp, nil); close(done) }()

	go cli.Write(frame(sample))
	ack := readAck(t, cli)
	if !strings.Contains(ack, "MSA|AE|MSG00001\r") {
		t.Fatalf("ack = %q, want AE", ack)
	}
	if p, _, _ := spool.Peek(dir); p != 0 {
		t.Fatalf("pending = %d", p)
	}
	cli.Close()
	<-done
}

func TestServeOverTCP(t *testing.T) {
	sp, _ := spool.Open(t.TempDir())
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	ctx, cancel := context.WithCancel(context.Background())
	done := make(chan struct{})
	go func() { Serve(ctx, ln, sp, nil); close(done) }()

	c, err := net.Dial("tcp", ln.Addr().String())
	if err != nil {
		t.Fatal(err)
	}
	c.SetDeadline(time.Now().Add(5 * time.Second))
	c.Write(frame(sample))
	if ack := readAck(t, c); !strings.Contains(ack, "MSA|AA|") {
		t.Fatalf("ack = %q", ack)
	}
	cancel()
	select {
	case <-done:
	case <-time.After(5 * time.Second):
		t.Fatal("Serve did not stop")
	}
	c.Close()
	if p, _, _ := sp.Counts(); p != 1 {
		t.Fatalf("pending = %d", p)
	}
}
