package sim

import (
	"context"
	"fmt"
	"os"
	"path/filepath"
	"sync"
	"time"
)

// DropConfig configures RunDrop.
type DropConfig struct {
	Dir           string
	Rate          float64 // files per second; 0 or less writes as fast as possible
	Count         int     // files to drop
	RunID         string
	PickupTimeout time.Duration // per file, default 30 s
}

// RunDrop writes Count HL7 files into cfg.Dir the way an instrument share
// would: each is written as <name>.hl7.tmp and renamed to <name>.hl7, so the
// agent never sees a half-written file. Latency is the time from the rename
// until the file is gone from Dir, which means the agent moved it to
// processed/. A file still there after PickupTimeout is Failed and is left.
func RunDrop(ctx context.Context, cfg DropConfig) Result {
	if cfg.PickupTimeout <= 0 {
		cfg.PickupTimeout = 30 * time.Second
	}
	res := Result{Kind: "drop", Sent: cfg.Count}
	start := time.Now()
	var (
		mu  sync.Mutex
		lat []time.Duration
		wg  sync.WaitGroup
	)
	record := func(ok bool, d time.Duration) {
		mu.Lock()
		defer mu.Unlock()
		if ok {
			res.OK++
			lat = append(lat, d)
		} else {
			res.Failed++
		}
	}
	for i := 0; i < cfg.Count; i++ {
		if cfg.Rate > 0 {
			sched := start.Add(time.Duration(float64(i) / cfg.Rate * float64(time.Second)))
			if d := time.Until(sched); d > 0 {
				select {
				case <-time.After(d):
				case <-ctx.Done():
				}
			}
		}
		if ctx.Err() != nil {
			record(false, 0)
			continue
		}
		final := filepath.Join(cfg.Dir, fmt.Sprintf("sim-%s-%d.hl7", cfg.RunID, i))
		tmp := final + ".tmp"
		if err := os.WriteFile(tmp, Message(cfg.RunID, i, time.Now()), 0o644); err != nil {
			record(false, 0)
			continue
		}
		if err := os.Rename(tmp, final); err != nil {
			_ = os.Remove(tmp)
			record(false, 0)
			continue
		}
		written := time.Now()
		wg.Add(1)
		go func() {
			defer wg.Done()
			deadline := written.Add(cfg.PickupTimeout)
			for {
				if _, err := os.Lstat(final); os.IsNotExist(err) {
					record(true, time.Since(written))
					return
				}
				if time.Now().After(deadline) || ctx.Err() != nil {
					record(false, 0)
					return
				}
				time.Sleep(10 * time.Millisecond)
			}
		}()
	}
	wg.Wait()
	res.Elapsed = time.Since(start)
	summarise(&res, lat)
	return res
}
