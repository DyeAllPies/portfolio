// Command lab-sim plays a lab instrument for the edge agent: it sends synthetic
// ORU^R01 messages over MLLP and drops synthetic .hl7 files into the agent's
// watch folder, then prints throughput and p50/p95 latency.
//
// It sits on the LAN side, next to the instrument, and carries synthetic data
// only. It uses no TLS because it never crosses the trust boundary; the agent
// holds the mutual TLS and post-quantum link to the gateway.
package main

import (
	"context"
	"flag"
	"fmt"
	"os"
	"os/signal"
	"time"

	"github.com/DyeAllPies/portfolio/lab-sim/internal/sim"
)

func main() {
	fs := flag.NewFlagSet("lab-sim", flag.ExitOnError)
	mllpAddr := fs.String("mllp", "", "send ORU^R01 over MLLP to host:port (empty = skip)")
	dropDir := fs.String("drop", "", "drop .hl7 files into this watch folder (empty = skip); the real agent moves a file 1-3 s after it lands (1 s settle time plus a 1 s poll), so pickup latency is that long")
	rate := fs.Float64("rate", 10, "messages per second")
	count := fs.Int("count", 100, "messages per mode")
	conns := fs.Int("conns", 1, "parallel MLLP connections")
	pickup := fs.Duration("pickup-timeout", 30*time.Second, "how long a dropped file may stay in the folder before it counts as failed")
	asJSON := fs.Bool("json", false, "print one JSON object per mode")
	runID := fs.String("run-id", fmt.Sprintf("%x", time.Now().Unix()), "run id used in message control ids and file names")
	_ = fs.Parse(os.Args[1:])

	if *mllpAddr == "" && *dropDir == "" {
		fmt.Fprintln(os.Stderr, "lab-sim: set -mllp, -drop or both")
		fs.SetOutput(os.Stderr)
		fs.Usage()
		os.Exit(2)
	}

	ctx, stop := signal.NotifyContext(context.Background(), os.Interrupt)
	defer stop()

	var results []sim.Result
	if *mllpAddr != "" {
		results = append(results, sim.RunMLLP(ctx, sim.MLLPConfig{
			Addr: *mllpAddr, Rate: *rate, Count: *count, Conns: *conns, RunID: *runID,
		}))
	}
	if *dropDir != "" {
		results = append(results, sim.RunDrop(ctx, sim.DropConfig{
			Dir: *dropDir, Rate: *rate, Count: *count, RunID: *runID, PickupTimeout: *pickup,
		}))
	}

	failed := 0
	for _, r := range results {
		if *asJSON {
			fmt.Println(r.JSON())
		} else {
			fmt.Println(r.String())
		}
		failed += r.Failed
	}
	if failed > 0 {
		os.Exit(1)
	}
}
