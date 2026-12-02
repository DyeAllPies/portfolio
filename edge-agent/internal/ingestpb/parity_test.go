package ingestpb

import (
	"bytes"
	"errors"
	"io/fs"
	"os"
	"testing"
)

func norm(b []byte) []byte { return bytes.ReplaceAll(b, []byte("\r\n"), []byte("\n")) }

// TestProtoMatchesGateway keeps the agent's copy of the contract identical to
// the gateway's. The agent's image build has no gateway directory: then skip.
func TestProtoMatchesGateway(t *testing.T) {
	mine, err := os.ReadFile("../../proto/ingest.proto")
	if err != nil {
		t.Fatal(err)
	}
	theirs, err := os.ReadFile("../../../gateway/src/LabGateway/Protos/ingest.proto")
	if errors.Is(err, fs.ErrNotExist) {
		t.Skip("gateway proto not present")
	}
	if err != nil {
		t.Fatal(err)
	}
	if !bytes.Equal(norm(mine), norm(theirs)) {
		t.Fatal("edge-agent/proto/ingest.proto differs from the gateway's copy")
	}
}
