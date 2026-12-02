// Command edge-agent forwards HL7 messages from a lab instrument to the
// gateway over gRPC with mutual TLS.
package main

import (
	"context"
	"errors"
	"flag"
	"fmt"
	"log/slog"
	"math/rand/v2"
	"net"
	"os"
	"os/signal"
	"strings"
	"sync"
	"syscall"
	"time"

	"google.golang.org/grpc"
	"google.golang.org/grpc/credentials"

	"github.com/DyeAllPies/portfolio/edge-agent/internal/devpki"
	"github.com/DyeAllPies/portfolio/edge-agent/internal/dropfolder"
	"github.com/DyeAllPies/portfolio/edge-agent/internal/forward"
	"github.com/DyeAllPies/portfolio/edge-agent/internal/ingestpb"
	"github.com/DyeAllPies/portfolio/edge-agent/internal/mllp"
	"github.com/DyeAllPies/portfolio/edge-agent/internal/spool"
	"github.com/DyeAllPies/portfolio/edge-agent/internal/tlsconf"
)

func main() {
	if len(os.Args) < 2 {
		usage()
		os.Exit(2)
	}
	var err error
	switch os.Args[1] {
	case "run":
		err = runCmd(os.Args[2:])
	case "devcerts":
		err = devcertsCmd(os.Args[2:])
	case "status":
		err = statusCmd(os.Args[2:])
	default:
		usage()
		os.Exit(2)
	}
	if err != nil {
		fmt.Fprintln(os.Stderr, "edge-agent:", err)
		os.Exit(1)
	}
}

func usage() {
	fmt.Fprintln(os.Stderr, "usage: edge-agent run|devcerts|status [flags]")
}

// envFlags lets every flag also come from EDGE_AGENT_<NAME> ("-" becomes "_");
// a flag given on the command line wins.
func envFlags(fs *flag.FlagSet, args []string) error {
	if err := fs.Parse(args); err != nil {
		return err
	}
	set := map[string]bool{}
	fs.Visit(func(f *flag.Flag) { set[f.Name] = true })
	var err error
	fs.VisitAll(func(f *flag.Flag) {
		if set[f.Name] || err != nil {
			return
		}
		key := "EDGE_AGENT_" + strings.ToUpper(strings.ReplaceAll(f.Name, "-", "_"))
		if v, ok := os.LookupEnv(key); ok && v != "" {
			if e := f.Value.Set(v); e != nil {
				err = fmt.Errorf("%s: %w", key, e)
			}
		}
	})
	return err
}

func runCmd(args []string) error {
	host, _ := os.Hostname()
	fs := flag.NewFlagSet("run", flag.ContinueOnError)
	id := fs.String("id", host, "agent id sent with each message")
	spoolDir := fs.String("spool", "", "spool directory")
	watch := fs.String("watch", "", "drop folder to watch for .hl7 files")
	mllpAddr := fs.String("mllp", "", "MLLP listen address, e.g. :2575")
	gateway := fs.String("gateway", "", "gateway gRPC address host:port")
	ca := fs.String("ca", "", "CA certificate that signed the gateway's certificate")
	cert := fs.String("cert", "", "agent client certificate")
	key := fs.String("key", "", "agent client key")
	serverName := fs.String("server-name", "gateway", "name expected in the gateway certificate")
	poll := fs.Duration("poll", time.Second, "drop folder poll interval")
	settle := fs.Duration("settle", time.Second, "a file must be unchanged this long before it is taken")
	if err := envFlags(fs, args); err != nil {
		return err
	}
	if *spoolDir == "" || *gateway == "" {
		return errors.New("-spool and -gateway are required")
	}
	if *watch == "" && *mllpAddr == "" {
		return errors.New("give at least one of -watch and -mllp")
	}
	if *ca == "" || *cert == "" || *key == "" {
		return errors.New("-ca, -cert and -key are required (there is no plaintext mode)")
	}
	log := slog.New(slog.NewTextHandler(os.Stderr, nil))

	sp, err := spool.Open(*spoolDir)
	if err != nil {
		return err
	}
	cfg, err := tlsconf.Client(*ca, *cert, *key, *serverName)
	if err != nil {
		return err
	}
	cc, err := grpc.NewClient(*gateway, grpc.WithTransportCredentials(credentials.NewTLS(cfg)))
	if err != nil {
		return err
	}
	defer cc.Close()

	ctx, stop := signal.NotifyContext(context.Background(), os.Interrupt, syscall.SIGTERM)
	defer stop()

	var wg sync.WaitGroup
	if *watch != "" {
		if err := os.MkdirAll(*watch, 0o755); err != nil {
			return err
		}
		w := &dropfolder.Watcher{Dir: *watch, Spool: sp, Settle: *settle, Log: log}
		wg.Add(1)
		go func() { defer wg.Done(); w.Run(ctx, *poll) }()
	}
	if *mllpAddr != "" {
		ln, err := net.Listen("tcp", *mllpAddr)
		if err != nil {
			stop()
			wg.Wait()
			return err
		}
		wg.Add(1)
		go func() { defer wg.Done(); mllp.Serve(ctx, ln, sp, log) }()
	}
	f := &forward.Forwarder{
		Spool: sp, Client: ingestpb.NewIngestClient(cc), AgentID: *id,
		Timeout: 15 * time.Second, Backoff: forward.DefaultBackoff,
		Jitter: rand.Float64, Idle: time.Second, Log: log,
		Sleep: func(ctx context.Context, d time.Duration) error {
			t := time.NewTimer(d)
			defer t.Stop()
			select {
			case <-ctx.Done():
				return ctx.Err()
			case <-t.C:
				return nil
			}
		},
	}
	log.Info("edge-agent started", "id", *id, "gateway", *gateway, "watch", *watch, "mllp", *mllpAddr)
	err = f.Run(ctx)
	stop()
	wg.Wait()
	log.Info("edge-agent stopped")
	return err
}

func devcertsCmd(args []string) error {
	fs := flag.NewFlagSet("devcerts", flag.ContinueOnError)
	out := fs.String("out", "", "directory to write the dev CA, gateway and agent certificates to")
	if err := envFlags(fs, args); err != nil {
		return err
	}
	if *out == "" {
		return errors.New("-out is required")
	}
	return devpki.WriteAll(*out, time.Now())
}

func statusCmd(args []string) error {
	fs := flag.NewFlagSet("status", flag.ContinueOnError)
	dir := fs.String("spool", "", "spool directory")
	if err := envFlags(fs, args); err != nil {
		return err
	}
	if *dir == "" {
		return errors.New("-spool is required")
	}
	p, r, err := spool.Peek(*dir)
	if err != nil {
		return err
	}
	fmt.Printf("pending=%d rejected=%d\n", p, r)
	return nil
}
