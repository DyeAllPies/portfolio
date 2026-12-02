// Package spool is the agent's on-disk buffer: a message stays in pending/
// until the gateway acknowledges it.
package spool

import (
	"crypto/sha256"
	"encoding/hex"
	"errors"
	"fmt"
	"os"
	"path/filepath"
	"runtime"
	"sort"
	"strings"
	"sync"
	"time"
)

// Spool holds messages in dir/pending, dir/rejected and dir/tmp.
type Spool struct {
	dir string
}

var (
	counterMu   sync.Mutex
	counterLast int64
)

// nextCounter is a strictly increasing nanosecond counter.
func nextCounter() int64 {
	counterMu.Lock()
	defer counterMu.Unlock()
	n := time.Now().UnixNano()
	if n <= counterLast {
		n = counterLast + 1
	}
	counterLast = n
	return n
}

// Open creates the spool directories and removes leftovers in tmp/ (a write
// the previous run did not finish).
func Open(dir string) (*Spool, error) {
	for _, sub := range []string{"pending", "rejected", "tmp"} {
		if err := os.MkdirAll(filepath.Join(dir, sub), 0o755); err != nil {
			return nil, err
		}
	}
	s := &Spool{dir: dir}
	entries, err := os.ReadDir(filepath.Join(dir, "tmp"))
	if err != nil {
		return nil, err
	}
	for _, e := range entries {
		if err := os.RemoveAll(filepath.Join(dir, "tmp", e.Name())); err != nil {
			return nil, err
		}
	}
	return s, nil
}

func (s *Spool) path(sub, name string) string { return filepath.Join(s.dir, sub, name) }

// Add stores data durably (write to tmp/, fsync, rename into pending/, fsync
// the directory) and returns the entry's name.
func (s *Spool) Add(data []byte) (string, error) {
	if len(data) == 0 {
		return "", errors.New("spool: empty message")
	}
	sum := sha256.Sum256(data)
	name := fmt.Sprintf("%020d-%s.hl7", nextCounter(), hex.EncodeToString(sum[:])[:12])
	tmp := s.path("tmp", name)
	f, err := os.OpenFile(tmp, os.O_WRONLY|os.O_CREATE|os.O_EXCL, 0o644)
	if err != nil {
		return "", err
	}
	if _, err := f.Write(data); err != nil {
		f.Close()
		os.Remove(tmp)
		return "", err
	}
	if err := f.Sync(); err != nil {
		f.Close()
		os.Remove(tmp)
		return "", err
	}
	if err := f.Close(); err != nil {
		os.Remove(tmp)
		return "", err
	}
	if err := os.Rename(tmp, s.path("pending", name)); err != nil {
		os.Remove(tmp)
		return "", err
	}
	syncDir(s.path("pending", ""))
	return name, nil
}

// syncDir fsyncs a directory; the error is ignored (Windows cannot do it).
func syncDir(dir string) {
	if runtime.GOOS == "windows" {
		return
	}
	d, err := os.Open(dir)
	if err != nil {
		return
	}
	_ = d.Sync()
	d.Close()
}

func listHL7(dir string) ([]string, error) {
	entries, err := os.ReadDir(dir)
	if err != nil {
		return nil, err
	}
	var names []string
	for _, e := range entries {
		if !e.IsDir() && strings.HasSuffix(e.Name(), ".hl7") {
			names = append(names, e.Name())
		}
	}
	sort.Strings(names)
	return names, nil
}

// Pending lists the pending entries, oldest first.
func (s *Spool) Pending() ([]string, error) {
	return listHL7(s.path("pending", ""))
}

// Read returns a pending entry's bytes.
func (s *Spool) Read(name string) ([]byte, error) {
	return os.ReadFile(s.path("pending", filepath.Base(name)))
}

// Done deletes a pending entry (the gateway accepted it).
func (s *Spool) Done(name string) error {
	return os.Remove(s.path("pending", filepath.Base(name)))
}

// Reject moves a pending entry to rejected/ and writes the gateway's ack
// beside it as <name>.ack. The bytes are kept.
func (s *Spool) Reject(name string, ack string) error {
	name = filepath.Base(name)
	if err := os.Rename(s.path("pending", name), s.path("rejected", name)); err != nil {
		return err
	}
	return os.WriteFile(s.path("rejected", name+".ack"), []byte(ack), 0o644)
}

// Counts returns the number of pending and rejected entries.
func (s *Spool) Counts() (pending, rejected int, err error) {
	return Peek(s.dir)
}

// Peek counts the entries in dir/pending and dir/rejected and nothing else:
// it creates, sweeps and writes nothing, so it is safe against a live agent's
// spool (Open would delete the agent's in-flight tmp/ file). A missing
// directory counts 0.
func Peek(dir string) (pending, rejected int, err error) {
	count := func(sub string) (int, error) {
		names, err := listHL7(filepath.Join(dir, sub))
		if errors.Is(err, os.ErrNotExist) {
			return 0, nil
		}
		return len(names), err
	}
	if pending, err = count("pending"); err != nil {
		return 0, 0, err
	}
	if rejected, err = count("rejected"); err != nil {
		return 0, 0, err
	}
	return pending, rejected, nil
}
