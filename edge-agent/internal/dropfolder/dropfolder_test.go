package dropfolder

import (
	"bytes"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"github.com/DyeAllPies/portfolio/edge-agent/internal/spool"
)

var t0 = time.Date(2026, 1, 2, 3, 4, 5, 0, time.UTC)

type fixture struct {
	t   *testing.T
	dir string
	sp  *spool.Spool
	w   *Watcher
	now time.Time
}

func newFixture(t *testing.T) *fixture {
	t.Helper()
	f := &fixture{t: t, dir: t.TempDir(), now: t0.Add(time.Hour)}
	sp, err := spool.Open(t.TempDir())
	if err != nil {
		t.Fatal(err)
	}
	f.sp = sp
	f.w = &Watcher{Dir: f.dir, Spool: sp, Settle: time.Second, Now: func() time.Time { return f.now }}
	return f
}

func (f *fixture) write(name string, data []byte) {
	f.t.Helper()
	p := filepath.Join(f.dir, name)
	if err := os.WriteFile(p, data, 0o644); err != nil {
		f.t.Fatal(err)
	}
	if err := os.Chtimes(p, t0, t0); err != nil {
		f.t.Fatal(err)
	}
}

func (f *fixture) scan() int {
	f.t.Helper()
	n, err := f.w.Scan()
	if err != nil {
		f.t.Fatal(err)
	}
	return n
}

func (f *fixture) pending() int {
	p, _, _ := f.sp.Counts()
	return p
}

func TestTakenAfterSettleBytesIntact(t *testing.T) {
	f := newFixture(t)
	body := []byte("MSH|^~\\&|A\rPID|1\rOBX|1\r")
	f.write("a.hl7", body)
	if n := f.scan(); n != 0 {
		t.Fatalf("first scan took %d: a file is only taken when a second scan sees it unchanged", n)
	}
	if n := f.scan(); n != 1 {
		t.Fatalf("second scan took %d, want 1", n)
	}
	names, _ := f.sp.Pending()
	if len(names) != 1 {
		t.Fatalf("pending = %v", names)
	}
	got, _ := f.sp.Read(names[0])
	if !bytes.Equal(got, body) {
		t.Fatalf("spooled %q, want %q", got, body)
	}
	if _, err := os.Stat(filepath.Join(f.dir, "processed", "a.hl7")); err != nil {
		t.Fatalf("not in processed/: %v", err)
	}
	if _, err := os.Stat(filepath.Join(f.dir, "a.hl7")); !os.IsNotExist(err) {
		t.Fatal("file still in the drop folder")
	}
	if n := f.scan(); n != 0 || f.pending() != 1 {
		t.Fatalf("a taken file was taken again (n=%d pending=%d)", n, f.pending())
	}
}

func TestNotTakenWhileSizeChanges(t *testing.T) {
	f := newFixture(t)
	f.write("g.hl7", []byte("MSH|1\r"))
	f.scan()
	f.write("g.hl7", []byte("MSH|1\rPID|1\r")) // still being copied: bigger, same mtime
	if n := f.scan(); n != 0 || f.pending() != 0 {
		t.Fatalf("grown file taken (n=%d)", n)
	}
	if n := f.scan(); n != 1 {
		t.Fatalf("stable file not taken (n=%d)", n)
	}
}

func TestNotTakenWhenMtimeChanges(t *testing.T) {
	f := newFixture(t)
	f.write("m.hl7", []byte("MSH|1\r"))
	f.scan()
	later := t0.Add(time.Minute)
	if err := os.Chtimes(filepath.Join(f.dir, "m.hl7"), later, later); err != nil {
		t.Fatal(err)
	}
	if n := f.scan(); n != 0 {
		t.Fatalf("file with a new mtime taken (n=%d)", n)
	}
}

func TestNotTakenBeforeSettle(t *testing.T) {
	f := newFixture(t)
	f.now = t0.Add(500 * time.Millisecond) // mtime is 0.5s old, Settle is 1s
	f.write("s.hl7", []byte("MSH|1\r"))
	f.scan()
	if n := f.scan(); n != 0 || f.pending() != 0 {
		t.Fatalf("taken before Settle (n=%d)", n)
	}
	f.now = t0.Add(2 * time.Second)
	if n := f.scan(); n != 1 {
		t.Fatalf("not taken after Settle (n=%d)", n)
	}
}

func TestIgnored(t *testing.T) {
	f := newFixture(t)
	f.write("note.txt", []byte("hello"))
	f.write("empty.hl7", nil)
	if err := os.Mkdir(filepath.Join(f.dir, "dir.hl7"), 0o755); err != nil {
		t.Fatal(err)
	}
	f.scan()
	f.scan()
	if f.pending() != 0 {
		t.Fatalf("pending = %d, want 0", f.pending())
	}
	if _, err := os.Stat(filepath.Join(f.dir, "note.txt")); err != nil {
		t.Fatal("the .txt file was touched")
	}
}

func TestUpperCaseExtension(t *testing.T) {
	f := newFixture(t)
	f.write("U.HL7", []byte("MSH|1\r"))
	f.scan()
	if n := f.scan(); n != 1 {
		t.Fatalf("n = %d", n)
	}
}

func TestNameCollisionGetsSuffix(t *testing.T) {
	f := newFixture(t)
	f.write("c.hl7", []byte("MSH|1\r"))
	f.scan()
	f.scan()
	f.write("c.hl7", []byte("MSH|2\r"))
	f.scan()
	f.scan()
	if f.pending() != 2 {
		t.Fatalf("pending = %d, want 2", f.pending())
	}
	es, err := os.ReadDir(filepath.Join(f.dir, "processed"))
	if err != nil || len(es) != 2 {
		t.Fatalf("processed = %v, %v", es, err)
	}
	var plain, suffixed int
	for _, e := range es {
		switch n := e.Name(); {
		case n == "c.hl7":
			plain++
		case strings.HasPrefix(n, "c-") && strings.HasSuffix(n, ".hl7"):
			suffixed++
		}
	}
	if plain != 1 || suffixed != 1 {
		t.Fatalf("processed names = %v", es)
	}
}
