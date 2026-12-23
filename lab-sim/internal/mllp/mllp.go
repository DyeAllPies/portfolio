// Package mllp holds the MLLP framing the lab simulator needs: write a framed
// message, read a framed reply and pull the acknowledgement code out of it.
package mllp

import (
	"bufio"
	"errors"
	"fmt"
	"io"
	"strings"
)

const (
	startByte = 0x0B
	endByte   = 0x1C
	cr        = 0x0D

	// MaxFrame is the largest accepted payload.
	MaxFrame = 1 << 20
)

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

// Frame wraps msg in an MLLP frame: 0x0B, msg, 0x1C, 0x0D.
func Frame(msg []byte) []byte {
	out := make([]byte, 0, len(msg)+3)
	out = append(out, startByte)
	out = append(out, msg...)
	return append(out, endByte, cr)
}

// AckCode returns MSA-1 of an acknowledgement, such as AA, AE or AR. It is an
// error when the payload has no MSA segment.
func AckCode(ack []byte) (string, error) {
	segs := strings.FieldsFunc(string(ack), func(r rune) bool { return r == '\r' || r == '\n' })
	for _, s := range segs {
		if strings.HasPrefix(s, "MSA|") {
			parts := strings.Split(s, "|")
			return parts[1], nil
		}
	}
	return "", errors.New("mllp: no MSA segment in reply")
}
