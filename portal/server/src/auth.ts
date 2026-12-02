import { randomBytes } from "node:crypto";
import {
  generateAuthenticationOptions,
  generateRegistrationOptions,
  verifyAuthenticationResponse,
  verifyRegistrationResponse,
  type AuthenticationResponseJSON,
  type AuthenticatorTransport,
  type RegistrationResponseJSON,
} from "@simplewebauthn/server";
import { Router, type NextFunction, type Request, type Response } from "express";
import type { Config } from "./config.js";
import type { Actor } from "./audit.js";
import { currentUser } from "./rbac.js";
import type { MemoryStore } from "./store.js";
import type { AuditEntry, User } from "./types.js";

export const COOKIE = "portal_sid";

export interface Ctx {
  config: Config;
  store: MemoryStore;
  now: () => number;
  log: (actor: Actor, action: string, patientId: string | null, outcome: AuditEntry["outcome"], detail?: string) => void;
}

const token = () => randomBytes(32).toString("base64url");

function readCookie(req: Request, name: string): string | undefined {
  for (const part of (req.headers.cookie ?? "").split(";")) {
    const i = part.indexOf("=");
    if (i > 0 && part.slice(0, i).trim() === name) return part.slice(i + 1).trim();
  }
  return undefined;
}

function cookieOptions(ctx: Ctx) {
  return {
    httpOnly: true,
    sameSite: "strict" as const,
    path: "/",
    secure: ctx.config.rpOrigin.startsWith("https"),
  };
}

export function sessionMiddleware(ctx: Ctx) {
  return (req: Request, res: Response, next: NextFunction): void => {
    const sid = readCookie(req, COOKIE);
    const session = sid ? ctx.store.sessions.get(sid) : undefined;
    if (sid && session) {
      if (session.expiresAt <= ctx.now()) {
        ctx.store.sessions.delete(sid);
      } else {
        const user = ctx.store.users.get(session.userId);
        if (user) {
          res.locals.user = user;
          res.locals.sid = sid;
        }
      }
    }
    next();
  };
}

function startSession(ctx: Ctx, res: Response, user: User): void {
  const sid = token();
  const ttl = ctx.config.sessionTtlMin * 60_000;
  ctx.store.sessions.set(sid, { userId: user.id, expiresAt: ctx.now() + ttl });
  res.cookie(COOKIE, sid, { ...cookieOptions(ctx), maxAge: ttl });
}

export function publicUser(u: User) {
  return { id: u.id, username: u.username, displayName: u.displayName, role: u.role, patientId: u.patientId };
}

const isObject = (v: unknown): v is Record<string, unknown> => typeof v === "object" && v !== null && !Array.isArray(v);

export function authRouter(ctx: Ctx): Router {
  const { config, store } = ctx;
  const r = Router();

  r.post("/register/options", async (req, res) => {
    const body = isObject(req.body) ? req.body : {};
    const username = typeof body.username === "string" ? body.username : "";
    const sessionUser = currentUser(res);
    const target = store.userByUsername(username);
    if (sessionUser) {
      if (!target || target.id !== sessionUser.id) {
        res.status(403).json({ error: "Not allowed" });
        return;
      }
    } else {
      const codeOk = body.enrolmentCode === config.enrolCode;
      if (!target || !codeOk || store.credentialsFor(target.id).length > 0) {
        res.status(403).json({ error: "Not allowed" });
        return;
      }
    }
    const user = target!;
    const options = await generateRegistrationOptions({
      rpName: config.rpName,
      rpID: config.rpId,
      userName: user.username,
      userDisplayName: user.displayName,
      userID: new TextEncoder().encode(user.id),
      attestationType: "none",
      authenticatorSelection: { residentKey: "required", userVerification: "preferred" },
      excludeCredentials: store.credentialsFor(user.id).map((c) => ({
        id: c.id,
        transports: c.transports as AuthenticatorTransport[],
      })),
    });
    const challengeId = token();
    store.putChallenge(challengeId, { challenge: options.challenge, kind: "register", userId: user.id }, ctx.now());
    res.json({ challengeId, options });
  });

  r.post("/register/verify", async (req, res) => {
    const body = isObject(req.body) ? req.body : {};
    const challenge = typeof body.challengeId === "string" ? store.takeChallenge(body.challengeId, ctx.now()) : undefined;
    const user = challenge?.kind === "register" && challenge.userId ? store.users.get(challenge.userId) : undefined;
    if (!challenge || !user || !isObject(body.response)) {
      res.status(401).json({ error: "Registration failed" });
      return;
    }
    const sessionUser = currentUser(res);
    if (sessionUser && sessionUser.id !== user.id) {
      res.status(403).json({ error: "Not allowed" });
      return;
    }
    try {
      const v = await verifyRegistrationResponse({
        response: body.response as unknown as RegistrationResponseJSON,
        expectedChallenge: challenge.challenge,
        expectedOrigin: config.rpOrigin,
        expectedRPID: config.rpId,
        requireUserVerification: false,
      });
      if (!v.verified) throw new Error("not verified");
      const c = v.registrationInfo.credential;
      if (store.credentials.has(c.id)) throw new Error("duplicate credential");
      // Checked after the await and in the same tick as the write: another enrolment
      // for this user may have finished while this one was being verified.
      if (!sessionUser && store.credentialsFor(user.id).length > 0) {
        ctx.log(null, "auth.register.denied", user.patientId, "denied", `passkey already enrolled for ${user.id}`);
        res.status(403).json({ error: "Not allowed" });
        return;
      }
      store.credentials.set(c.id, {
        id: c.id,
        userId: user.id,
        publicKey: c.publicKey,
        counter: c.counter,
        transports: c.transports ?? [],
        createdAt: new Date(ctx.now()).toISOString(),
      });
    } catch {
      res.status(401).json({ error: "Registration failed" });
      return;
    }
    startSession(ctx, res, user);
    res.status(201).json({ user: publicUser(user) });
  });

  r.post("/login/options", async (_req, res) => {
    const options = await generateAuthenticationOptions({ rpID: config.rpId, userVerification: "preferred" });
    const challengeId = token();
    store.putChallenge(challengeId, { challenge: options.challenge, kind: "login", userId: null }, ctx.now());
    res.json({ challengeId, options });
  });

  r.post("/login/verify", async (req, res) => {
    const body = isObject(req.body) ? req.body : {};
    let actor: Actor = null;
    const fail = (why: string) => {
      ctx.log(actor, "auth.login.failed", null, "denied", why);
      res.status(401).json({ error: "Sign-in failed" });
    };
    const challenge = typeof body.challengeId === "string" ? store.takeChallenge(body.challengeId, ctx.now()) : undefined;
    if (!challenge || challenge.kind !== "login") return fail("unknown, expired or used challenge");
    const response = body.response;
    if (!isObject(response) || typeof response.id !== "string" || !isObject(response.response)) {
      return fail("malformed response");
    }
    const credential = store.credentials.get(response.id);
    const user = credential ? store.users.get(credential.userId) : undefined;
    if (!credential || !user) return fail("unknown credential");
    actor = user;
    const handle = response.response.userHandle;
    if (typeof handle === "string" && Buffer.from(handle, "base64url").toString("utf8") !== user.id) {
      return fail("user handle mismatch");
    }
    try {
      const v = await verifyAuthenticationResponse({
        response: response as unknown as AuthenticationResponseJSON,
        expectedChallenge: challenge.challenge,
        expectedOrigin: config.rpOrigin,
        expectedRPID: config.rpId,
        requireUserVerification: false,
        credential: {
          id: credential.id,
          publicKey: credential.publicKey as Uint8Array<ArrayBuffer>,
          counter: credential.counter,
          transports: credential.transports as AuthenticatorTransport[],
        },
      });
      if (!v.verified) throw new Error("not verified");
      credential.counter = v.authenticationInfo.newCounter;
    } catch {
      return fail("signature or challenge check failed");
    }
    startSession(ctx, res, user);
    ctx.log(user, "auth.login", user.patientId, "allowed");
    res.json({ user: publicUser(user) });
  });

  r.post("/logout", (_req, res) => {
    const sid = res.locals.sid as string | undefined;
    if (sid) store.sessions.delete(sid);
    res.clearCookie(COOKIE, cookieOptions(ctx));
    res.status(204).end();
  });

  return r;
}
