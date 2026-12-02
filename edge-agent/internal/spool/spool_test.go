package spool

import (
	"bytes"
	"os"
	"path/filepath"
	"reflect"
	"testing"
)

func TestOrder(t *testing.T) {
	s, err := Open(t.TempDir())
	if err != nil {
		t.Fatal(err)
	}
	var want []string
	for _, m := range []string{"one", "two", "three", "four"} {
		n, err := s.Add([]byte(m))
		if err != nil {
			t.Fatal(err)
		}
		want = append(want, n)
	}
	got, err := s.Pending()
	if err != nil {
		t.Fatal(err)
	}
	if !reflect.DeepEqual(got, want) {
		t.Fatalf("Pending = %v, want %v", got, want)
	}
	data, err := s.Read(got[0])
	if err != nil || string(data) != "one" {
		t.Fatalf("Read = %q, %v", data, err)
	}
}

func TestSameBytesTwoEntries(t *testing.T) {
	s, _ := Open(t.TempDir())
	a, err := s.Add([]byte("same"))
	if err != nil {
		t.Fatal(err)
	}
	b, err := s.Add([]byte("same"))
	if err != nil {
		t.Fatal(err)
	}
	if a == b {
		t.Fatal("same name twice")
	}
	if p, _, _ := s.Counts(); p != 2 {
		t.Fatalf("pending = %d", p)
	}
}

func TestEmptyAddIsError(t *testing.T) {
	s, _ := Open(t.TempDir())
	if _, err := s.Add(nil); err == nil {
		t.Fatal("want error")
	}
	if _, err := s.Add([]byte{}); err == nil {
		t.Fatal("want error")
	}
}

func TestReopenKeepsPending(t *testing.T) {
	dir := t.TempDir()
	s, _ := Open(dir)
	n, _ := s.Add([]byte("keep me\r"))
	s2, err := Open(dir)
	if err != nil {
		t.Fatal(err)
	}
	got, _ := s2.Pending()
	if len(got) != 1 || got[0] != n {
		t.Fatalf("Pending = %v", got)
	}
}

func TestOpenSweepsTmp(t *testing.T) {
	dir := t.TempDir()
	if _, err := Open(dir); err != nil {
		t.Fatal(err)
	}
	left := filepath.Join(dir, "tmp", "half-written")
	if err := os.WriteFile(left, []byte("x"), 0o644); err != nil {
		t.Fatal(err)
	}
	if _, err := Open(dir); err != nil {
		t.Fatal(err)
	}
	if _, err := os.Stat(left); !os.IsNotExist(err) {
		t.Fatalf("leftover survived Open: %v", err)
	}
}

func TestRejectKeepsBytesAndWritesAck(t *testing.T) {
	dir := t.TempDir()
	s, _ := Open(dir)
	body := []byte("MSH|^~\\&|x\rPID|1\r")
	n, _ := s.Add(body)
	if err := s.Reject(n, "MSH|ACK\rMSA|AE|1\r"); err != nil {
		t.Fatal(err)
	}
	if p, r, _ := s.Counts(); p != 0 || r != 1 {
		t.Fatalf("counts = %d, %d", p, r)
	}
	got, err := os.ReadFile(filepath.Join(dir, "rejected", n))
	if err != nil || !bytes.Equal(got, body) {
		t.Fatalf("rejected bytes = %q, %v", got, err)
	}
	ack, err := os.ReadFile(filepath.Join(dir, "rejected", n+".ack"))
	if err != nil || string(ack) != "MSH|ACK\rMSA|AE|1\r" {
		t.Fatalf("ack = %q, %v", ack, err)
	}
}

func TestDone(t *testing.T) {
	s, _ := Open(t.TempDir())
	n, _ := s.Add([]byte("x"))
	if err := s.Done(n); err != nil {
		t.Fatal(err)
	}
	if p, _, _ := s.Counts(); p != 0 {
		t.Fatalf("pending = %d", p)
	}
}

func TestPeekLeavesTmpAndCreatesNothing(t *testing.T) {
	empty := t.TempDir()
	p, r, err := Peek(empty)
	if err != nil || p != 0 || r != 0 {
		t.Fatalf("Peek empty = %d %d %v", p, r, err)
	}
	if es, _ := os.ReadDir(empty); len(es) != 0 {
		t.Fatalf("Peek created %d entries", len(es))
	}
	if p, r, err := Peek(filepath.Join(empty, "missing")); err != nil || p != 0 || r != 0 {
		t.Fatalf("Peek missing = %d %d %v", p, r, err)
	}

	dir := t.TempDir()
	s, _ := Open(dir)
	s.Add([]byte("a"))
	n, _ := s.Add([]byte("b"))
	s.Reject(n, "ack")
	left := filepath.Join(dir, "tmp", "in-flight")
	if err := os.WriteFile(left, []byte("x"), 0o644); err != nil {
		t.Fatal(err)
	}
	p, r, err = Peek(dir)
	if err != nil || p != 1 || r != 1 {
		t.Fatalf("Peek = %d %d %v", p, r, err)
	}
	if _, err := os.Stat(left); err != nil {
		t.Fatalf("Peek removed the tmp file: %v", err)
	}
}
