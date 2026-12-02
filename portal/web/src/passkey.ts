import { browserSupportsWebAuthn, startAuthentication, startRegistration } from "@simplewebauthn/browser";
import { api, ApiError } from "./api";
import type { User } from "./types";

export async function signIn(): Promise<User> {
  const { challengeId, options } = await api.loginOptions();
  const response = await startAuthentication({ optionsJSON: options });
  const { user } = await api.loginVerify(challengeId, response);
  return user;
}

export async function enrol(username: string, code: string): Promise<User> {
  const { challengeId, options } = await api.registerOptions(username, code);
  const response = await startRegistration({ optionsJSON: options });
  const { user } = await api.registerVerify(challengeId, response);
  return user;
}

export function passkeyMessage(err: unknown): string {
  if (err instanceof ApiError && err.status === 401) return "Sign-in failed. Try again or enrol a passkey first.";
  if (err instanceof ApiError && err.status === 403) {
    return "Not allowed. Check the username and enrolment code; a passkey may already exist.";
  }
  if ((err as { name?: string } | null)?.name === "NotAllowedError") return "The passkey request was cancelled or timed out.";
  return "Something went wrong. Try again.";
}

export const passkeysSupported = () => browserSupportsWebAuthn();
