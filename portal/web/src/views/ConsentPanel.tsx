import { useState } from "react";
import { api, ApiError } from "../api";
import { formatTime } from "../format";
import type { Consent, ConsentableClinician } from "../types";

interface Props {
  clinicians: ConsentableClinician[];
  consents: Consent[];
  onChanged: () => void | Promise<void>;
  onExpired: () => void;
}

export function ConsentPanel({ clinicians, consents, onChanged, onExpired }: Props) {
  const [busy, setBusy] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const act = async (clinicianId: string, call: () => Promise<unknown>) => {
    setBusy(clinicianId);
    setError(null);
    try {
      try {
        await call();
      } catch (e) {
        if (e instanceof ApiError && e.status === 401) onExpired();
        else setError("Could not update access. Try again.");
        return;
      }
      try {
        await onChanged();
      } catch {
        setError("Your change was saved, but the list could not refresh. Reload the page to see it.");
      }
    } finally {
      setBusy(null);
    }
  };

  const name = (id: string) => clinicians.find((c) => c.id === id)?.displayName ?? id;
  const past = consents.filter((c) => c.revokedAt !== null);

  return (
    <div>
      <p className="muted">
        Access is for care only. You can withdraw it at any time, and every read of your results is logged.
      </p>
      {error && <p role="alert" className="alert">{error}</p>}
      <ul className="plain">
        {clinicians.map((c) => {
          const active = consents.find((k) => k.clinicianId === c.id && k.revokedAt === null);
          return (
            <li key={c.id}>
              <strong>{c.displayName}</strong>
              {active ? (
                <>
                  <span>Access granted ({formatTime(active.grantedAt)})</span>
                  <button disabled={busy === c.id} onClick={() => act(c.id, () => api.revokeConsent(active.id))}>
                    Revoke access to {c.displayName}
                  </button>
                </>
              ) : (
                <>
                  <span>No access</span>
                  <button disabled={busy === c.id} onClick={() => act(c.id, () => api.grantConsent(c.id))}>
                    Grant access to {c.displayName}
                  </button>
                </>
              )}
            </li>
          );
        })}
      </ul>
      {past.length > 0 && (
        <>
          <h3>Past consents</h3>
          <ul>
            {past.map((c) => (
              <li key={c.id}>
                {name(c.clinicianId)}: revoked {formatTime(c.revokedAt)}
              </li>
            ))}
          </ul>
        </>
      )}
    </div>
  );
}
