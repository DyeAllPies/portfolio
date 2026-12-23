// Package sim generates synthetic HL7 traffic and measures how fast the edge
// agent takes it.
package sim

import (
	_ "embed"
	"fmt"
	"strings"
	"time"
)

//go:embed samples/oru_r01.hl7
var template string

// Message returns the synthetic ORU^R01 template with MSH-7 set to at and
// MSH-10 set to SIM<runID>-<n>. Segments are CR-separated and the message ends
// with a CR.
func Message(runID string, n int, at time.Time) []byte {
	t := strings.ReplaceAll(template, "\r\n", "\r")
	t = strings.ReplaceAll(t, "\n", "\r")
	segs := strings.Split(strings.TrimRight(t, "\r"), "\r")
	// MSH-1 is the bar itself, so MSH-n is index n-1 of the split.
	msh := strings.Split(segs[0], "|")
	msh[6] = at.Format("20060102150405")
	msh[9] = fmt.Sprintf("SIM%s-%d", runID, n)
	segs[0] = strings.Join(msh, "|")
	return []byte(strings.Join(segs, "\r") + "\r")
}
