// Package mllp is a minimal HL7 MLLP listener. An instrument sends a framed
// message; the agent spools it and answers with an ACK. That ACK means the
// message is stored on the agent's disk, not that the gateway has it.
package mllp

import (
	"bufio"
	"context"
	"errors"
	"fmt"
	"io"
	"log/slog"
	"net"
	"strings"
	"sync"
	"time"

	"github.com/DyeAllPies/portfolio/edge-agent/internal/spool"
)

const (
	startByte = 0x0B
	endByte   = 0x1C
	cr        = 0x0D

	// MaxFrame is the largest accepted payload.
	MaxFrame = 1 << 20
)

// now is the ACK clock; tests replace it.
var now = time.Now

// ReadFrame reads one frame: 0x0B, the payload, 0x1C 0x0D. A clean end of
// input before a frame starts returns io.EOF. A missing start byte, an end of
// input inside a frame, a bad terminator or a payload over max are errors.
func ReadFrame(r *bufio.Reader, max int) ([]byte, error) {
	b, err := r.ReadByte()
	if err != nil {
		return nil, err
	}
	if b != startByte {
		return nil, fmt.Errorf("mllp: expected start byte 0x0B, got 0x%02X", b)
	}
	var payload []byte
	for {
		b, err := r.ReadByte()
		if err != nil {
			if errors.Is(err, io.EOF) {
				return nil, io.ErrUnexpectedEOF
			}
			return nil, err
		}
		if b == endByte {
			next, err := r.ReadByte()
			if err != nil {
				if errors.Is(err, io.EOF) {
					return nil, io.ErrUnexpectedEOF
				}
				return nil, err
			}
			if next != cr {
				return nil, errors.New("mllp: end byte 0x1C not followed by 0x0D")
			}
			return payload, nil
		}
		if len(payload) >= max {
			return nil, fmt.Errorf("mllp: frame larger than %d bytes", max)
		}
		payload = append(payload, b)
	}
}

func field(parts []string, n int) string {
	if n-1 < len(parts) {
		return parts[n-1]
	}
	return ""
}

func component(s string, n int) string {
	c := strings.Split(s, "^")
	if n-1 < len(c) {
		return c[n-1]
	}
	return ""
}

// Ack builds a framed HL7 ACK for msg, shaped like the gateway's: sending and
// receiving application/facility swapped, MSH-9 ACK^<event>^ACK, then MSA.
func Ack(msg []byte, code string) []byte {
	ts := now().UTC().Format("20060102150405")
	var parts []string
	text := string(msg)
	if strings.HasPrefix(text, "MSH|") {
		first := text
		if i := strings.IndexAny(first, "\r\n"); i >= 0 {
			first = first[:i]
		}
		parts = strings.Split(first, "|")
	}
	// parts[0] is "MSH", so MSH-n is parts[n-1].
	event := component(field(parts, 9), 2)
	if event == "" {
		event = "R01"
	}
	version := component(field(parts, 12), 1)
	if version == "" {
		version = "2.5.1"
	}
	control := component(field(parts, 10), 1)
	body := strings.Join([]string{"MSH", "^~\\&", field(parts, 5), field(parts, 6), field(parts, 3), field(parts, 4),
		ts, "", "ACK^" + event + "^ACK", "ACK" + ts, "P", version}, "|") + "\r" +
		strings.Join([]string{"MSA", code, control}, "|") + "\r"
	out := make([]byte, 0, len(body)+3)
	out = append(out, startByte)
	out = append(out, body...)
	return append(out, endByte, cr)
}

// Serve accepts connections until ctx is cancelled. Each frame is spooled
// first and only then answered AA; if the spool fails the answer is AE and the
// instrument resends.
func Serve(ctx context.Context, ln net.Listener, sp *spool.Spool, log *slog.Logger) {
	if log == nil {
		log = slog.New(slog.DiscardHandler)
	}
	var mu sync.Mutex
	conns := map[net.Conn]struct{}{}
	var wg sync.WaitGroup
	go func() {
		<-ctx.Done()
		ln.Close()
		mu.Lock()
		for c := range conns {
			c.Close()
		}
		mu.Unlock()
	}()
	for {
		c, err := ln.Accept()
		if err != nil {
			if ctx.Err() == nil {
				log.Error("mllp accept failed", "err", err)
			}
			break
		}
		mu.Lock()
		conns[c] = struct{}{}
		mu.Unlock()
		wg.Add(1)
		go func() {
			defer wg.Done()
			handle(c, sp, log)
			mu.Lock()
			delete(conns, c)
			mu.Unlock()
		}()
	}
	wg.Wait()
}

// handle serves one connection and closes it.
func handle(c net.Conn, sp *spool.Spool, log *slog.Logger) {
	defer c.Close()
	if log == nil {
		log = slog.New(slog.DiscardHandler)
	}
	r := bufio.NewReader(c)
	for {
		msg, err := ReadFrame(r, MaxFrame)
		if err != nil {
			if !errors.Is(err, io.EOF) && !errors.Is(err, net.ErrClosed) {
				log.Warn("mllp frame error", "remote", c.RemoteAddr().String(), "err", err)
			}
			return
		}
		code := "AA"
		name, err := sp.Add(msg)
		if err != nil {
			code = "AE"
			log.Error("mllp spool failed", "err", err)
		} else {
			log.Info("mllp spooled", "entry", name, "bytes", len(msg))
		}
		if _, err := c.Write(Ack(msg, code)); err != nil {
			log.Warn("mllp ack write failed", "err", err)
			return
		}
	}
}
