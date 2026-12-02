import path from "node:path";
import express, { type NextFunction, type Request, type Response } from "express";
import { record } from "./audit.js";
import { authRouter, sessionMiddleware, type Ctx } from "./auth.js";
import type { Config } from "./config.js";
import { GatewayError, type FhirGateway } from "./gateway.js";
import type { MemoryStore } from "./store.js";
import { reseed } from "./seed.js";
import { apiRouter } from "./routes.js";

export interface AppDeps {
  config: Config;
  store: MemoryStore;
  gateway: FhirGateway;
  now?: () => number;
}

function jsonOnly(req: Request, res: Response, next: NextFunction): void {
  const hasBody = Number(req.headers["content-length"] ?? 0) > 0 || req.headers["transfer-encoding"] !== undefined;
  if ((req.method === "POST" || req.method === "DELETE") && hasBody && !req.is("application/json")) {
    res.status(415).json({ error: "Content-Type must be application/json" });
    return;
  }
  next();
}

export function createApp({ config, store, gateway, now = Date.now }: AppDeps) {
  const ctx: Ctx = {
    config,
    store,
    now,
    log: (actor, action, patientId, outcome, detail) =>
      void record(store, actor, action, patientId, outcome, detail, new Date(now())),
  };
  const app = express();
  app.disable("x-powered-by");
  app.use(jsonOnly);
  app.use(express.json({ limit: "100kb" }));
  app.use(sessionMiddleware(ctx));

  app.use("/api/auth", authRouter(ctx));
  if (config.testReset) {
    app.post("/api/test/reset", (_req, res) => {
      reseed(store);
      res.status(204).end();
    });
  }
  app.use("/api", apiRouter(ctx, gateway));
  app.use("/api", (_req, res) => {
    res.status(404).json({ error: "Not found" });
  });

  if (config.webDist) {
    const dist = path.resolve(config.webDist);
    app.use(express.static(dist));
    app.get("/{*splat}", (_req, res) => {
      res.sendFile(path.join(dist, "index.html"));
    });
  }

  app.use((err: unknown, _req: Request, res: Response, _next: NextFunction) => {
    if (err instanceof GatewayError) {
      res.status(502).json({ error: err.message });
      return;
    }
    const status = (err as { status?: number }).status;
    if (typeof status === "number" && status >= 400 && status < 500) {
      res.status(status).json({ error: "Bad request" });
      return;
    }
    res.status(500).json({ error: "Internal error" });
  });

  return app;
}
