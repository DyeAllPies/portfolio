package sim

import (
	"bufio"
	"context"
	"fmt"
	"net"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"testing"
	"time"

	"github.com/DyeAllPies/portfolio/lab-sim/internal/mllp"
)

func TestPercentile(t *testing.T) {
	var s []time.Duration
	for i := 1; i <= 100; i++ {
		s = append(s, time.Duration(i)*time.Millisecond)
	}
	for _, c := range []struct {
		p    float64
		want time.Duration
	}{{50, 50 * time.Millisecond}, {95, 95 * time.Millisecond}, {100, 100 * time.Millisecond}} {
		if got := Percentile(s, c.p); got != c.want {
			t.Fatalf("p%v = %v, want %v", c.p, got, c.want)
		}
	}
	one := []time.Duration{7 * time.Millisecond}
	for _, p := range []float64{0, 50, 95, 100} {
		if got := Percentile(one, p); got != 7*time.Millisecond {
			t.Fatalf("one element p%v = %v", p, got)
		}
	}
	if got := Percentile(nil, 50); got != 0 {
		t.Fatalf("empty = %v", got)
	}
}

func TestMessageUnique(t *testing.T) {
	at := time.Date(2026, 11, 30, 14, 30, 0, 0, time.UTC)
	seen := map[string]bool{}
	for n := 0; n < 50; n++ {
		m := Message("run1", n, at)
		s := string(m)
		if !strings.HasPrefix(s, `MSH|^~\&|`) {
			t.Fatalf("bad start %q", s[:12])
		}
		if strings.Contains(s, "\n") {
			t.Fatal("message has an LF")
		}
		if !strings.HasSuffix(s, "\r") {
			t.Fatal("message does not end with CR")
		}
		f := strings.Split(strings.SplitN(s, "\r", 2)[0], "|")
		if f[8] != "ORU^R01^ORU_R01" {
			t.Fatalf("MSH-9 = %q", f[8])
		}
		if f[6] != "20261130143000" {
			t.Fatalf("MSH-7 = %q", f[6])
		}
		seen[f[9]] = true
	}
	if len(seen) != 50 {
		t.Fatalf("%d distinct control ids, want 50", len(seen))
	}
}

// fakeMLLP answers on 127.0.0.1 and records the control ids it sees.
type fakeMLLP struct {
	ln    net.Listener
	mu    sync.Mutex
	ids   []string
	count int
	delay time.Duration
	code  func(n int) string
}

func newFake(t *testing.T, delay time.Duration, code func(n int) string) *fakeMLLP {
	t.Helper()
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	f := &fakeMLLP{ln: ln, delay: delay, code: code}
	t.Cleanup(func() { ln.Close() })
	go func() {
		for {
			c, err := ln.Accept()
			if err != nil {
				return
			}
			go f.serve(c)
		}
	}()
	return f
}

func (f *fakeMLLP) serve(c net.Conn) {
	defer c.Close()
	rd := bufio.NewReader(c)
	for {
		msg, err := mllp.ReadFrame(rd, mllp.MaxFrame)
		if err != nil {
			return
		}
		f.mu.Lock()
		f.ids = append(f.ids, strings.Split(strings.SplitN(string(msg), "\r", 2)[0], "|")[9])
		f.count++
		n := f.count
		f.mu.Unlock()
		time.Sleep(f.delay)
		code := "AA"
		if f.code != nil {
			code = f.code(n)
		}
		if _, err := c.Write(mllp.Frame([]byte("MSH|^~\\&|A\rMSA|" + code + "|x\r"))); err != nil {
			return
		}
	}
}

func TestRunMLLP(t *testing.T) {
	f := newFake(t, 0, nil)
	r := RunMLLP(context.Background(), MLLPConfig{Addr: f.ln.Addr().String(), Rate: 500, Count: 20, Conns: 2, RunID: "t"})
	if r.Sent != 20 || r.OK != 20 || r.Failed != 0 {
		t.Fatalf("%+v", r)
	}
	if !(r.P50 <= r.P95 && r.P95 <= r.Max) {
		t.Fatalf("p50 %v p95 %v max %v", r.P50, r.P95, r.Max)
	}
	f.mu.Lock()
	defer f.mu.Unlock()
	seen := map[string]bool{}
	for _, id := range f.ids {
		seen[id] = true
	}
	if len(f.ids) != 20 || len(seen) != 20 {
		t.Fatalf("server saw %d messages, %d distinct", len(f.ids), len(seen))
	}
}

func TestRunMLLPRejected(t *testing.T) {
	f := newFake(t, 0, func(n int) string {
		if n%2 == 0 {
			return "AE"
		}
		return "AA"
	})
	r := RunMLLP(context.Background(), MLLPConfig{Addr: f.ln.Addr().String(), Rate: 500, Count: 20, Conns: 1, RunID: "t"})
	if r.OK != 10 || r.Failed != 10 {
		t.Fatalf("%+v", r)
	}
}

func TestRunMLLPLatencyFloor(t *testing.T) {
	f := newFake(t, 30*time.Millisecond, nil)
	r := RunMLLP(context.Background(), MLLPConfig{Addr: f.ln.Addr().String(), Rate: 100, Count: 5, Conns: 1, RunID: "t"})
	if r.OK != 5 {
		t.Fatalf("%+v", r)
	}
	if r.P50 < 30*time.Millisecond {
		t.Fatalf("p50 = %v, want at least 30ms", r.P50)
	}
}

func TestRunDrop(t *testing.T) {
	dir := t.TempDir()
	processed := filepath.Join(dir, "processed")
	if err := os.Mkdir(processed, 0o755); err != nil {
		t.Fatal(err)
	}
	stop := make(chan struct{})
	done := make(chan struct{})
	go func() { // plays the agent
		defer close(done)
		for {
			select {
			case <-stop:
				return
			case <-time.After(5 * time.Millisecond):
			}
			ents, _ := os.ReadDir(dir)
			for _, e := range ents {
				if strings.HasSuffix(e.Name(), ".hl7") {
					time.Sleep(20 * time.Millisecond)
					_ = os.Rename(filepath.Join(dir, e.Name()), filepath.Join(processed, e.Name()))
				}
			}
		}
	}()
	r := RunDrop(context.Background(), DropConfig{Dir: dir, Rate: 100, Count: 10, RunID: "t", PickupTimeout: 5 * time.Second})
	close(stop)
	<-done
	if r.Sent != 10 || r.OK != 10 || r.Failed != 0 {
		t.Fatalf("%+v", r)
	}
	if r.P50 < 20*time.Millisecond {
		t.Fatalf("p50 = %v, want at least 20ms", r.P50)
	}
	ents, _ := os.ReadDir(processed)
	if len(ents) != 10 {
		t.Fatalf("%d files in processed, want 10", len(ents))
	}
	for _, e := range ents {
		if !strings.HasSuffix(e.Name(), ".hl7") {
			t.Fatalf("name %q", e.Name())
		}
		b, err := os.ReadFile(filepath.Join(processed, e.Name()))
		if err != nil {
			t.Fatal(err)
		}
		s := string(b)
		if !strings.HasPrefix(s, "MSH|") || !strings.HasSuffix(s, "\r") || strings.Contains(s, "\n") {
			t.Fatalf("not a CR-separated message: %q", s)
		}
	}
	left, _ := filepath.Glob(filepath.Join(dir, "*.tmp"))
	if len(left) != 0 {
		t.Fatalf("tmp files left: %v", left)
	}
}

func TestRunDropNotPicked(t *testing.T) {
	dir := t.TempDir()
	r := RunDrop(context.Background(), DropConfig{Dir: dir, Rate: 100, Count: 3, RunID: "t", PickupTimeout: 150 * time.Millisecond})
	if r.Failed != 3 || r.OK != 0 {
		t.Fatalf("%+v", r)
	}
	for i := 0; i < 3; i++ {
		if _, err := os.Stat(filepath.Join(dir, fmt.Sprintf("sim-t-%d.hl7", i))); err != nil {
			t.Fatal(err)
		}
	}
}
