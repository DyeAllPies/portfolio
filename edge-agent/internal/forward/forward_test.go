package forward

import (
	"bytes"
	"context"
	"crypto/tls"
	"crypto/x509"
	"errors"
	"net"
	"os"
	"path/filepath"
	"sync"
	"testing"
	"time"

	"google.golang.org/grpc"
	"google.golang.org/grpc/backoff"
	"google.golang.org/grpc/credentials"
	"google.golang.org/grpc/test/bufconn"

	"github.com/DyeAllPies/portfolio/edge-agent/internal/devpki"
	"github.com/DyeAllPies/portfolio/edge-agent/internal/ingestpb"
	"github.com/DyeAllPies/portfolio/edge-agent/internal/spool"
	"github.com/DyeAllPies/portfolio/edge-agent/internal/tlsconf"
)

// ---- table tests ----------------------------------------------------------

func TestClassify(t *testing.T) {
	rows := []struct {
		name  string
		reply *ingestpb.SubmitReply
		err   error
		want  Action
	}{
		{"AA", &ingestpb.SubmitReply{Code: "AA"}, nil, Delete},
		{"AE", &ingestpb.SubmitReply{Code: "AE"}, nil, Reject},
		{"AR", &ingestpb.SubmitReply{Code: "AR"}, nil, Reject},
		{"XX", &ingestpb.SubmitReply{Code: "XX"}, nil, Keep},
		{"empty code", &ingestpb.SubmitReply{Code: ""}, nil, Keep},
		{"lower case aa", &ingestpb.SubmitReply{Code: "aa"}, nil, Keep},
		{"nil reply", nil, nil, Keep},
		{"error", nil, errors.New("down"), Keep},
		{"error with AA reply", &ingestpb.SubmitReply{Code: "AA"}, errors.New("down"), Keep},
	}
	for _, r := range rows {
		t.Run(r.name, func(t *testing.T) {
			if got := Classify(r.reply, r.err); got != r.want {
				t.Fatalf("got %v, want %v", got, r.want)
			}
		})
	}
}

func TestBackoffDelay(t *testing.T) {
	b := DefaultBackoff
	if b.Base != 500*time.Millisecond || b.Max != 30*time.Second {
		t.Fatalf("defaults = %+v", b)
	}
	half := func(d time.Duration, j float64) time.Duration { return time.Duration(float64(d) * (0.5 + 0.5*j)) }
	rows := []struct {
		name    string
		attempt int
		jitter  float64
		want    time.Duration
	}{
		{"attempt 0 jitter 0", 0, 0, b.Base / 2},
		{"attempt 0 jitter 1", 0, 1, b.Base},
		{"attempt 3 jitter 1", 3, 1, 8 * b.Base},
		{"attempt 6 clamps", 6, 1, b.Max},
		{"attempt 100 jitter 0", 100, 0, half(b.Max, 0)},
		{"attempt 100 jitter 0.5", 100, 0.5, half(b.Max, 0.5)},
		{"attempt 100 jitter 1", 100, 1, b.Max},
		{"attempt 63", 63, 1, b.Max},
		{"attempt -1", -1, 0.5, b.Delay(0, 0.5)},
	}
	for _, r := range rows {
		t.Run(r.name, func(t *testing.T) {
			if got := b.Delay(r.attempt, r.jitter); got != r.want {
				t.Fatalf("got %v, want %v", got, r.want)
			}
		})
	}
}

// ---- Run with a stub client -----------------------------------------------

type stubClient struct {
	mu    sync.Mutex
	calls int
	fn    func(n int, req *ingestpb.SubmitRequest) (*ingestpb.SubmitReply, error)
}

func (s *stubClient) Submit(_ context.Context, req *ingestpb.SubmitRequest, _ ...grpc.CallOption) (*ingestpb.SubmitReply, error) {
	s.mu.Lock()
	s.calls++
	n := s.calls
	s.mu.Unlock()
	return s.fn(n, req)
}

func TestRunBackoffSequenceAndReset(t *testing.T) {
	sp, err := spool.Open(t.TempDir())
	if err != nil {
		t.Fatal(err)
	}
	if _, err := sp.Add([]byte("MSH|1\r")); err != nil {
		t.Fatal(err)
	}
	bo := Backoff{Base: 100 * time.Millisecond, Max: 10 * time.Second}
	const jitter = 0.25
	const idle = 7 * time.Second

	client := &stubClient{fn: func(n int, _ *ingestpb.SubmitRequest) (*ingestpb.SubmitReply, error) {
		if n == 4 {
			return &ingestpb.SubmitReply{Code: "AA"}, nil
		}
		return nil, errors.New("gateway down")
	}}
	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()
	var sleeps []time.Duration
	f := &Forwarder{
		Spool: sp, Client: client, AgentID: "a", Timeout: time.Second, Backoff: bo, Idle: idle,
		Jitter: func() float64 { return jitter },
		Sleep: func(ctx context.Context, d time.Duration) error {
			sleeps = append(sleeps, d)
			if d == idle {
				// a new message arrives while the agent idles; its first try fails
				if _, err := sp.Add([]byte("MSH|2\r")); err != nil {
					t.Error(err)
				}
			}
			if len(sleeps) == 5 {
				cancel()
				return ctx.Err()
			}
			return nil
		},
	}
	if err := f.Run(ctx); err != nil {
		t.Fatal(err)
	}
	want := []time.Duration{bo.Delay(0, jitter), bo.Delay(1, jitter), bo.Delay(2, jitter), idle, bo.Delay(0, jitter)}
	if len(sleeps) != len(want) {
		t.Fatalf("sleeps = %v, want %v", sleeps, want)
	}
	for i := range want {
		if sleeps[i] != want[i] {
			t.Fatalf("sleeps = %v, want %v", sleeps, want)
		}
	}
	if p, _, _ := sp.Counts(); p != 1 {
		t.Fatalf("pending = %d, want the second message only", p)
	}
}

// ---- the whole path over bufconn with real mutual TLS ----------------------

type fakeServer struct {
	ingestpb.UnimplementedIngestServer
	mu    sync.Mutex
	calls int
	got   []*ingestpb.SubmitRequest
	reply func(*ingestpb.SubmitRequest) *ingestpb.SubmitReply
}

func (s *fakeServer) Submit(_ context.Context, req *ingestpb.SubmitRequest) (*ingestpb.SubmitReply, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.calls++
	s.got = append(s.got, req)
	if s.reply != nil {
		return s.reply(req), nil
	}
	return &ingestpb.SubmitReply{Code: "AA", ControlId: "C1", Ack: "MSH|ACK\rMSA|AA|C1\r"}, nil
}

func (s *fakeServer) count() int {
	s.mu.Lock()
	defer s.mu.Unlock()
	return s.calls
}

type dialer struct {
	mu sync.Mutex
	ln *bufconn.Listener
}

func (d *dialer) set(ln *bufconn.Listener) { d.mu.Lock(); d.ln = ln; d.mu.Unlock() }
func (d *dialer) dial(ctx context.Context, _ string) (net.Conn, error) {
	d.mu.Lock()
	ln := d.ln
	d.mu.Unlock()
	return ln.DialContext(ctx)
}

type env struct {
	t       *testing.T
	pki     string
	rogue   string
	srvTLS  *tls.Config
	dialer  *dialer
	fake    *fakeServer
	sp      *spool.Spool
	dir     string
	stopSrv func()
}

func newEnv(t *testing.T) *env {
	t.Helper()
	now := time.Now()
	e := &env{t: t, pki: t.TempDir(), rogue: t.TempDir(), dialer: &dialer{}, fake: &fakeServer{}}
	if err := devpki.WriteAll(e.pki, now); err != nil {
		t.Fatal(err)
	}
	if err := devpki.WriteAll(e.rogue, now); err != nil {
		t.Fatal(err)
	}
	pair, err := tls.LoadX509KeyPair(filepath.Join(e.pki, "gateway.crt"), filepath.Join(e.pki, "gateway.key"))
	if err != nil {
		t.Fatal(err)
	}
	caPEM, err := os.ReadFile(filepath.Join(e.pki, "ca.crt"))
	if err != nil {
		t.Fatal(err)
	}
	pool := x509.NewCertPool()
	pool.AppendCertsFromPEM(caPEM)
	e.srvTLS = &tls.Config{
		MinVersion:   tls.VersionTLS12,
		Certificates: []tls.Certificate{pair},
		ClientAuth:   tls.RequireAndVerifyClientCert,
		ClientCAs:    pool,
	}
	e.dir = t.TempDir()
	e.sp, err = spool.Open(e.dir)
	if err != nil {
		t.Fatal(err)
	}
	e.startServer()
	t.Cleanup(func() { e.stopSrv() })
	return e
}

// startServer serves the fake on a fresh bufconn listener and points the dialer at it.
func (e *env) startServer() {
	ln := bufconn.Listen(1 << 20)
	srv := grpc.NewServer(grpc.Creds(credentials.NewTLS(e.srvTLS)))
	ingestpb.RegisterIngestServer(srv, e.fake)
	go srv.Serve(ln)
	e.dialer.set(ln)
	e.stopSrv = func() { srv.Stop(); ln.Close() }
}

// forwarder builds an agent whose client certificate comes from agentDir.
func (e *env) forwarder(agentDir string) *Forwarder {
	e.t.Helper()
	cfg, err := tlsconf.Client(filepath.Join(e.pki, "ca.crt"), filepath.Join(agentDir, "agent.crt"), filepath.Join(agentDir, "agent.key"), "gateway")
	if err != nil {
		e.t.Fatal(err)
	}
	cc, err := grpc.NewClient("passthrough:///gateway",
		grpc.WithContextDialer(e.dialer.dial),
		grpc.WithTransportCredentials(credentials.NewTLS(cfg)),
		grpc.WithConnectParams(grpc.ConnectParams{Backoff: backoff.Config{BaseDelay: 10 * time.Millisecond, MaxDelay: 50 * time.Millisecond, Multiplier: 1.2}, MinConnectTimeout: time.Second}))
	if err != nil {
		e.t.Fatal(err)
	}
	e.t.Cleanup(func() { cc.Close() })
	return &Forwarder{Spool: e.sp, Client: ingestpb.NewIngestClient(cc), AgentID: "test-agent", Timeout: 2 * time.Second}
}

func pendingCount(t *testing.T, sp *spool.Spool) int {
	t.Helper()
	p, _, err := sp.Counts()
	if err != nil {
		t.Fatal(err)
	}
	return p
}

func TestPassGoodCert(t *testing.T) {
	e := newEnv(t)
	body := []byte("MSH|^~\\&|A|B|C|D|2026||ORU^R01|MSG1|P|2.5.1\rPID|1\r")
	if _, err := e.sp.Add(body); err != nil {
		t.Fatal(err)
	}
	f := e.forwarder(e.pki)
	sent, err := f.Pass(context.Background())
	if err != nil || sent != 1 {
		t.Fatalf("Pass = %d, %v", sent, err)
	}
	if e.fake.count() != 1 || !bytes.Equal(e.fake.got[0].Hl7, body) {
		t.Fatalf("server saw %d calls, bytes %q", e.fake.count(), e.fake.got[0].GetHl7())
	}
	if e.fake.got[0].AgentId != "test-agent" || e.fake.got[0].Source == "" {
		t.Fatalf("request = %+v", e.fake.got[0])
	}
	if p := pendingCount(t, e.sp); p != 0 {
		t.Fatalf("pending = %d after AA", p)
	}
}

func TestPassRogueCertKeepsMessage(t *testing.T) {
	e := newEnv(t)
	if _, err := e.sp.Add([]byte("MSH|x\r")); err != nil {
		t.Fatal(err)
	}
	f := e.forwarder(e.rogue)
	sent, err := f.Pass(context.Background())
	if err == nil || sent != 0 {
		t.Fatalf("Pass = %d, %v; want an error", sent, err)
	}
	if e.fake.count() != 0 {
		t.Fatalf("server received %d requests from a rogue cert", e.fake.count())
	}
	if p := pendingCount(t, e.sp); p != 1 {
		t.Fatalf("pending = %d, want 1", p)
	}
}

func TestPassGatewayDownThenUp(t *testing.T) {
	e := newEnv(t)
	body := []byte("MSH|survivor\r")
	if _, err := e.sp.Add(body); err != nil {
		t.Fatal(err)
	}
	f := e.forwarder(e.pki)
	f.Timeout = time.Second

	e.stopSrv()
	if _, err := f.Pass(context.Background()); err == nil {
		t.Fatal("Pass succeeded with the gateway down")
	}
	if p := pendingCount(t, e.sp); p != 1 {
		t.Fatalf("pending = %d with the gateway down, want 1", p)
	}

	e.startServer()
	deadline := time.Now().Add(15 * time.Second)
	for pendingCount(t, e.sp) != 0 {
		if time.Now().After(deadline) {
			t.Fatal("message not delivered after the gateway came back")
		}
		f.Pass(context.Background())
		time.Sleep(20 * time.Millisecond)
	}
	if e.fake.count() != 1 || !bytes.Equal(e.fake.got[0].Hl7, body) {
		t.Fatalf("server calls = %d", e.fake.count())
	}
}

func TestPassRejectedMovesAsideAndContinues(t *testing.T) {
	e := newEnv(t)
	e.fake.reply = func(r *ingestpb.SubmitRequest) *ingestpb.SubmitReply {
		if bytes.Contains(r.Hl7, []byte("BAD")) {
			return &ingestpb.SubmitReply{Code: "AE", ControlId: "B", Ack: "MSH|ACK\rMSA|AE|B\r"}
		}
		return &ingestpb.SubmitReply{Code: "AA", ControlId: "G"}
	}
	bad, _ := e.sp.Add([]byte("MSH|BAD\r"))
	if _, err := e.sp.Add([]byte("MSH|GOOD\r")); err != nil {
		t.Fatal(err)
	}
	f := e.forwarder(e.pki)
	sent, err := f.Pass(context.Background())
	if err != nil || sent != 1 {
		t.Fatalf("Pass = %d, %v", sent, err)
	}
	if e.fake.count() != 2 {
		t.Fatalf("server calls = %d, want 2 (the next message is still sent)", e.fake.count())
	}
	p, r, _ := e.sp.Counts()
	if p != 0 || r != 1 {
		t.Fatalf("counts = pending %d rejected %d", p, r)
	}
	got, err := os.ReadFile(filepath.Join(e.dir, "rejected", bad))
	if err != nil || string(got) != "MSH|BAD" {
		t.Fatalf("rejected bytes = %q, %v", got, err)
	}
	ack, err := os.ReadFile(filepath.Join(e.dir, "rejected", bad+".ack"))
	if err != nil || string(ack) != "MSH|ACKMSA|AE|B" {
		t.Fatalf("ack = %q, %v", ack, err)
	}
}

func TestPassUnknownCodeKept(t *testing.T) {
	for _, code := range []string{"XX", ""} {
		t.Run("code="+code, func(t *testing.T) {
			e := newEnv(t)
			e.fake.reply = func(*ingestpb.SubmitRequest) *ingestpb.SubmitReply { return &ingestpb.SubmitReply{Code: code} }
			if _, err := e.sp.Add([]byte("MSH|x\r")); err != nil {
				t.Fatal(err)
			}
			f := e.forwarder(e.pki)
			if _, err := f.Pass(context.Background()); err == nil {
				t.Fatal("want an unexpected-reply error")
			}
			p, r, _ := e.sp.Counts()
			if p != 1 || r != 0 {
				t.Fatalf("counts = pending %d rejected %d", p, r)
			}
		})
	}
}
