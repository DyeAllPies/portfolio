package sim

import (
	"bufio"
	"context"
	"net"
	"sync"
	"time"

	"github.com/DyeAllPies/portfolio/lab-sim/internal/mllp"
)

// MLLPConfig configures RunMLLP.
type MLLPConfig struct {
	Addr    string
	Rate    float64 // messages per second; 0 or less sends as fast as the connections allow
	Count   int     // messages to send
	Conns   int     // parallel connections, at least 1
	RunID   string
	Timeout time.Duration // per message, default 10 s
}

// RunMLLP sends Count ORU^R01 messages to cfg.Addr and reads one ACK for each.
// The load is open loop: message i is scheduled at start + i/Rate and its
// latency is counted from that scheduled time, so a slow receiver shows up as
// latency rather than as a lower rate.
func RunMLLP(ctx context.Context, cfg MLLPConfig) Result {
	if cfg.Conns < 1 {
		cfg.Conns = 1
	}
	if cfg.Timeout <= 0 {
		cfg.Timeout = 10 * time.Second
	}
	res := Result{Kind: "mllp", Sent: cfg.Count}
	start := time.Now()
	jobs := make(chan int)
	var (
		mu  sync.Mutex
		lat []time.Duration
		wg  sync.WaitGroup
	)
	for w := 0; w < cfg.Conns; w++ {
		wg.Add(1)
		go func() {
			defer wg.Done()
			var conn net.Conn
			var rd *bufio.Reader
			defer func() {
				if conn != nil {
					conn.Close()
				}
			}()
			for i := range jobs {
				sched := start
				if cfg.Rate > 0 {
					sched = start.Add(time.Duration(float64(i) / cfg.Rate * float64(time.Second)))
				}
				if d := time.Until(sched); d > 0 {
					select {
					case <-time.After(d):
					case <-ctx.Done():
					}
				}
				ok := false
				if ctx.Err() == nil {
					if conn == nil {
						c, err := (&net.Dialer{Timeout: cfg.Timeout}).DialContext(ctx, "tcp", cfg.Addr)
						if err == nil {
							conn, rd = c, bufio.NewReader(c)
						}
					}
					if conn != nil {
						ok = exchange(conn, rd, cfg, i)
						if !ok && conn != nil {
							// the stream may be out of step after an error or a rejection; redial next time
							conn.Close()
							conn, rd = nil, nil
						}
					}
				}
				done := time.Now()
				mu.Lock()
				if ok {
					res.OK++
					lat = append(lat, done.Sub(sched))
				} else {
					res.Failed++
				}
				mu.Unlock()
			}
		}()
	}
	for i := 0; i < cfg.Count; i++ {
		jobs <- i
	}
	close(jobs)
	wg.Wait()
	res.Elapsed = time.Since(start)
	summarise(&res, lat)
	return res
}

// exchange sends message i and reports whether the reply was an AA.
func exchange(conn net.Conn, rd *bufio.Reader, cfg MLLPConfig, i int) bool {
	_ = conn.SetDeadline(time.Now().Add(cfg.Timeout))
	if _, err := conn.Write(mllp.Frame(Message(cfg.RunID, i, time.Now()))); err != nil {
		return false
	}
	reply, err := mllp.ReadFrame(rd, mllp.MaxFrame)
	if err != nil {
		return false
	}
	code, err := mllp.AckCode(reply)
	return err == nil && code == "AA"
}
