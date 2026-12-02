// Package dropfolder watches a directory for HL7 files and moves each one into
// the spool once it has stopped changing.
package dropfolder

import (
	"context"
	"fmt"
	"log/slog"
	"os"
	"path/filepath"
	"strings"
	"time"

	"github.com/DyeAllPies/portfolio/edge-agent/internal/spool"
)

type stamp struct {
	size  int64
	mtime time.Time
}

// Watcher polls Dir. A file is taken only when two consecutive scans saw the
// same size and mtime and the mtime is at least Settle old, so a file that is
// still being copied is never read.
type Watcher struct {
	Dir    string
	Spool  *spool.Spool
	Settle time.Duration
	Now    func() time.Time
	Log    *slog.Logger

	seen map[string]stamp
	// stuck holds files that were spooled but could not be moved to
	// processed/: they are not added twice in this process. After a restart
	// they are added again, which is safe because the gateway is idempotent.
	stuck map[string]stamp
}

func (w *Watcher) log() *slog.Logger {
	if w.Log != nil {
		return w.Log
	}
	return slog.New(slog.DiscardHandler)
}

func (w *Watcher) now() time.Time {
	if w.Now != nil {
		return w.Now()
	}
	return time.Now()
}

// Scan takes the settled files and returns how many it spooled.
func (w *Watcher) Scan() (int, error) {
	if w.seen == nil {
		w.seen = map[string]stamp{}
		w.stuck = map[string]stamp{}
	}
	entries, err := os.ReadDir(w.Dir)
	if err != nil {
		return 0, err
	}
	current := map[string]stamp{}
	taken := 0
	for _, e := range entries {
		name := e.Name()
		if !strings.EqualFold(filepath.Ext(name), ".hl7") {
			continue
		}
		info, err := e.Info()
		if err != nil || !info.Mode().IsRegular() || info.Size() == 0 {
			continue
		}
		cur := stamp{info.Size(), info.ModTime()}
		current[name] = cur
		if s, ok := w.stuck[name]; ok && s == cur {
			continue
		}
		prev, ok := w.seen[name]
		if !ok || prev != cur {
			continue
		}
		if w.now().Sub(cur.mtime) < w.Settle {
			continue
		}
		if err := w.take(name, cur); err != nil {
			w.log().Error("could not spool file", "file", name, "err", err)
			continue
		}
		taken++
	}
	w.seen = current
	for n := range w.stuck {
		if _, ok := current[n]; !ok {
			delete(w.stuck, n)
		}
	}
	return taken, nil
}

func (w *Watcher) take(name string, cur stamp) error {
	src := filepath.Join(w.Dir, name)
	data, err := os.ReadFile(src)
	if err != nil {
		return err
	}
	if int64(len(data)) != cur.size {
		return fmt.Errorf("file changed while reading")
	}
	entry, err := w.Spool.Add(data)
	if err != nil {
		return err
	}
	w.log().Info("spooled", "file", name, "entry", entry, "bytes", len(data))

	procDir := filepath.Join(w.Dir, "processed")
	dst := filepath.Join(procDir, name)
	if err := os.MkdirAll(procDir, 0o755); err == nil {
		if _, statErr := os.Lstat(dst); statErr == nil {
			ext := filepath.Ext(name)
			dst = filepath.Join(procDir, fmt.Sprintf("%s-%d%s", strings.TrimSuffix(name, ext), w.now().UnixNano(), ext))
		}
		err = os.Rename(src, dst)
		if err == nil {
			delete(w.seen, name)
			return nil
		}
		w.log().Error("spooled but could not move to processed", "file", name, "err", err)
	} else {
		w.log().Error("spooled but could not create processed", "file", name, "err", err)
	}
	w.stuck[name] = cur
	return nil
}

// Run scans every interval until ctx is cancelled.
func (w *Watcher) Run(ctx context.Context, every time.Duration) {
	t := time.NewTicker(every)
	defer t.Stop()
	for {
		if _, err := w.Scan(); err != nil {
			w.log().Error("scan failed", "dir", w.Dir, "err", err)
		}
		select {
		case <-ctx.Done():
			return
		case <-t.C:
		}
	}
}
