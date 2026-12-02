import { useState, type FormEvent } from "react";
import { enrol, passkeyMessage, passkeysSupported, signIn } from "../passkey";
import type { User } from "../types";

export function SignIn({ onSignedIn }: { onSignedIn: (user: User) => void }) {
  const [pending, setPending] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [username, setUsername] = useState("");
  const [code, setCode] = useState("");
  const supported = passkeysSupported();

  const run = async (action: () => Promise<User>) => {
    setPending(true);
    setError(null);
    try {
      onSignedIn(await action());
    } catch (e) {
      setError(passkeyMessage(e));
      setPending(false);
    }
  };

  const onEnrol = (e: FormEvent) => {
    e.preventDefault();
    void run(() => enrol(username, code));
  };

  const disabled = pending || !supported;

  return (
    <section>
      <h1>Sign in</h1>
      <p className="muted">Demo data only: every record here is synthetic.</p>
      {!supported && <p role="alert" className="alert">This browser does not support passkeys.</p>}
      {error && <p role="alert" className="alert">{error}</p>}
      <button disabled={disabled} onClick={() => void run(signIn)}>
        Sign in with a passkey
      </button>
      <form onSubmit={onEnrol}>
        <h2>Set up your first passkey</h2>
        <label>
          Username
          <input value={username} onChange={(e) => setUsername(e.target.value)} autoComplete="username" />
        </label>
        <label>
          Enrolment code
          <input value={code} onChange={(e) => setCode(e.target.value)} autoComplete="off" />
        </label>
        <button type="submit" disabled={disabled}>
          Create passkey
        </button>
      </form>
    </section>
  );
}
