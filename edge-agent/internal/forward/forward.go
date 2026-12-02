// Package forward sends spooled HL7 messages to the gateway over gRPC and
// removes one only after the gateway answers AA.
package forward

import (
	"context"
	"fmt"
	"log/slog"
	"time"

	"github.com/DyeAllPies/portfolio/edge-agent/internal/ingestpb"
	"github.com/DyeAllPies/portfolio/edge-agent/internal/spool"
)

// Action is what to do with a spooled message after a Submit.
type Action int

const (
	// Keep leaves the message pending.
	Keep Action = iota
	// Delete removes it: the gateway stored it.
	Delete
	// Reject moves it to rejected/: the gateway refused its content.
	Reject
)

// Classify decides from the outcome of Submit. A message is deleted only on an
// explicit AA reply; nothing is deleted on an error or an unknown code.
func Classify(reply *ingestpb.SubmitReply, err error) Action {
	if err != nil {
		return Keep
	}
	if reply == nil {
		return Keep
	}
	switch reply.GetCode() {
	case "AA":
		return Delete
	case "AE", "AR":
		return Reject
	default:
		return Keep
	}
}

// Backoff is a capped exponential delay with jitter.
type Backoff struct {
	Base, Max time.Duration
}

// DefaultBackoff is 500ms growing to 30s.
var DefaultBackoff = Backoff{Base: 500 * time.Millisecond, Max: 30 * time.Second}

// Delay is min(Max, Base<<attempt) scaled by (0.5 + 0.5*jitter), jitter in [0,1].
func (b Backoff) Delay(attempt int, jitter float64) time.Duration {
	if attempt < 0 {
		attempt = 0
	}
	d := b.Max
	if b.Base > 0 && attempt < 63 {
		if shifted := b.Base << uint(attempt); shifted > 0 && shifted>>uint(attempt) == b.Base && shifted < d {
			d = shifted
		}
	}
	if jitter < 0 {
		jitter = 0
	}
	if jitter > 1 {
		jitter = 1
	}
	return time.Duration(float64(d) * (0.5 + 0.5*jitter))
}

// Forwarder drains the spool to the gateway.
type Forwarder struct {
	Spool   *spool.Spool
	Client  ingestpb.IngestClient
	AgentID string
	Timeout time.Duration
	Backoff Backoff
	Jitter  func() float64
	Sleep   func(context.Context, time.Duration) error
	Idle    time.Duration
	Log     *slog.Logger
}

func (f *Forwarder) log() *slog.Logger {
	if f.Log != nil {
		return f.Log
	}
	return slog.New(slog.DiscardHandler)
}

// Pass sends the pending messages oldest first. A rejected message is moved
// aside and the pass goes on; any other failure stops the pass with an error
// and leaves the message pending. Message bodies are never logged.
func (f *Forwarder) Pass(ctx context.Context) (sent int, err error) {
	names, err := f.Spool.Pending()
	if err != nil {
		return 0, err
	}
	for _, name := range names {
		if err := ctx.Err(); err != nil {
			return sent, err
		}
		data, err := f.Spool.Read(name)
		if err != nil {
			return sent, err
		}
		cctx, cancel := context.WithTimeout(ctx, f.Timeout)
		reply, subErr := f.Client.Submit(cctx, &ingestpb.SubmitRequest{AgentId: f.AgentID, Source: name, Hl7: data})
		cancel()
		switch Classify(reply, subErr) {
		case Delete:
			if err := f.Spool.Done(name); err != nil {
				return sent, err
			}
			sent++
			f.log().Info("delivered", "name", name, "code", reply.GetCode(), "control_id", reply.GetControlId())
		case Reject:
			if err := f.Spool.Reject(name, reply.GetAck()); err != nil {
				return sent, err
			}
			f.log().Warn("rejected by gateway", "name", name, "code", reply.GetCode(), "control_id", reply.GetControlId())
		default:
			if subErr != nil {
				f.log().Warn("submit failed, message kept", "name", name, "err", subErr)
				return sent, subErr
			}
			f.log().Warn("unexpected reply, message kept", "name", name, "code", reply.GetCode())
			return sent, fmt.Errorf("unexpected reply code %q for %s", reply.GetCode(), name)
		}
	}
	return sent, nil
}

// Run passes until ctx is cancelled: backoff after an error, Idle after a
// clean pass. It returns nil on cancel.
func (f *Forwarder) Run(ctx context.Context) error {
	attempt := 0
	for ctx.Err() == nil {
		_, err := f.Pass(ctx)
		var wait time.Duration
		if err != nil {
			if ctx.Err() != nil {
				return nil
			}
			wait = f.Backoff.Delay(attempt, f.Jitter())
			attempt++
		} else {
			attempt = 0
			wait = f.Idle
		}
		if err := f.Sleep(ctx, wait); err != nil {
			return nil
		}
	}
	return nil
}
