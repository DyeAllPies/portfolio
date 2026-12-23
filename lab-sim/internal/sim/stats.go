package sim

import (
	"encoding/json"
	"fmt"
	"math"
	"slices"
	"strings"
	"time"
)

// Percentile returns the nearest-rank p-th percentile of sorted, which must be
// in ascending order. An empty slice returns 0.
func Percentile(sorted []time.Duration, p float64) time.Duration {
	n := len(sorted)
	if n == 0 {
		return 0
	}
	i := int(math.Ceil(p/100*float64(n))) - 1
	if i < 0 {
		i = 0
	}
	if i > n-1 {
		i = n - 1
	}
	return sorted[i]
}

// Result is the outcome of one run.
type Result struct {
	Kind              string
	Sent, OK, Failed  int
	Elapsed, P50, P95 time.Duration
	Max               time.Duration
}

// Throughput is OK messages per second of Elapsed.
func (r Result) Throughput() float64 {
	if r.Elapsed <= 0 {
		return 0
	}
	return float64(r.OK) / r.Elapsed.Seconds()
}

func ms(d time.Duration) float64 { return float64(d) / float64(time.Millisecond) }

// String is a small human-readable table.
func (r Result) String() string {
	var b strings.Builder
	fmt.Fprintf(&b, "%-12s %s\n", "kind", r.Kind)
	fmt.Fprintf(&b, "%-12s %d\n", "sent", r.Sent)
	fmt.Fprintf(&b, "%-12s %d\n", "ok", r.OK)
	fmt.Fprintf(&b, "%-12s %d\n", "failed", r.Failed)
	fmt.Fprintf(&b, "%-12s %.2f s\n", "elapsed", r.Elapsed.Seconds())
	fmt.Fprintf(&b, "%-12s %.2f /s\n", "throughput", r.Throughput())
	fmt.Fprintf(&b, "%-12s %.1f ms\n", "p50", ms(r.P50))
	fmt.Fprintf(&b, "%-12s %.1f ms\n", "p95", ms(r.P95))
	fmt.Fprintf(&b, "%-12s %.1f ms\n", "max", ms(r.Max))
	return b.String()
}

// JSON is the result as one JSON object.
func (r Result) JSON() string {
	out, _ := json.Marshal(struct {
		Kind       string  `json:"kind"`
		Sent       int     `json:"sent"`
		OK         int     `json:"ok"`
		Failed     int     `json:"failed"`
		ElapsedS   float64 `json:"elapsed_s"`
		Throughput float64 `json:"throughput_per_s"`
		P50        float64 `json:"p50_ms"`
		P95        float64 `json:"p95_ms"`
		Max        float64 `json:"max_ms"`
	}{r.Kind, r.Sent, r.OK, r.Failed, r.Elapsed.Seconds(), r.Throughput(), ms(r.P50), ms(r.P95), ms(r.Max)})
	return string(out)
}

// summarise fills the latency fields from the OK latencies.
func summarise(r *Result, lat []time.Duration) {
	slices.Sort(lat)
	r.P50 = Percentile(lat, 50)
	r.P95 = Percentile(lat, 95)
	if len(lat) > 0 {
		r.Max = lat[len(lat)-1]
	}
}
