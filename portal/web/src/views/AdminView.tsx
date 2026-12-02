import { useEffect, useState } from "react";
import { api, ApiError } from "../api";
import { formatTime } from "../format";
import type { AuditEntry } from "../types";

export function AdminView({ onExpired }: { onExpired: () => void }) {
  const [entries, setEntries] = useState<AuditEntry[] | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let live = true;
    api
      .audit()
      .then((a) => live && setEntries(a))
      .catch((e) => {
        if (!live) return;
        if (e instanceof ApiError && e.status === 401) onExpired();
        else setError("Could not load the audit log.");
      });
    return () => {
      live = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  return (
    <>
      <h1>Audit log</h1>
      {error && <p role="alert" className="alert">{error}</p>}
      {entries && entries.length === 0 && <p>No audit entries.</p>}
      {entries && entries.length > 0 && (
        <table>
          <thead>
            <tr>
              <th>Time</th>
              <th>Actor</th>
              <th>Role</th>
              <th>Action</th>
              <th>Patient</th>
              <th>Outcome</th>
              <th>Detail</th>
            </tr>
          </thead>
          <tbody>
            {entries.map((e) => (
              <tr key={e.id}>
                <td>{formatTime(e.at)}</td>
                <td>{e.actorId}</td>
                <td>{e.actorRole}</td>
                <td>{e.action}</td>
                <td>{e.patientId ?? "-"}</td>
                <td>{e.outcome}</td>
                <td>{e.detail ?? "-"}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </>
  );
}
