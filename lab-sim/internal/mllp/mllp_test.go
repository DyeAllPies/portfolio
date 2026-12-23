package mllp

import (
	"bufio"
	"bytes"
	"testing"
)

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

func TestFrameRoundTrip(t *testing.T) {
	m := []byte("MSH|^~\\&|A\rPID|1\r")
	got, err := ReadFrame(bufio.NewReader(bytes.NewReader(Frame(m))), MaxFrame)
	if err != nil {
		t.Fatal(err)
	}
	if !bytes.Equal(got, m) {
		t.Fatalf("got %q, want %q", got, m)
	}
}

func TestAckCode(t *testing.T) {
	for _, code := range []string{"AA", "AE", "AR"} {
		ack := []byte("MSH|^~\\&|X\rMSA|" + code + "|MSG1\r")
		got, err := AckCode(ack)
		if err != nil || got != code {
			t.Fatalf("AckCode = %q, %v; want %q", got, err, code)
		}
	}
	if _, err := AckCode([]byte("MSH|^~\\&|X\rPID|1\r")); err == nil {
		t.Fatal("want an error for a payload with no MSA")
	}
}
