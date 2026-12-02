import { useCallback, useEffect, useState } from "react";
import { api, ApiError } from "../api";
import { formatTime } from "../format";
import type { AuditEntry, Consent, ConsentableClinician, Result } from "../types";
import { ConsentPanel } from "./ConsentPanel";
import { ResultsTable } from "./ResultsTable";

export function PatientView({ onExpired }: { onExpired: () => void }) {
  const [results, setResults] = useState<Result[]>([]);
  const [consents, setConsents] = useState<Consent[]>([]);
  const [clinicians, setClinicians] = useState<ConsentableClinician[]>([]);
  const [log, setLog] = useState<AuditEntry[]>([]);
  const [loaded, setLoaded] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let live = true;
    Promise.all([api.results(), api.consents(), api.clinicians(), api.auditMine()])
      .then(([r, c, k, a]) => {
        if (!live) return;
        setResults(r.results);
        setConsents(c);
        setClinicians(k);
        setLog(a);
        setLoaded(true);
      })
      .catch((e) => {
        if (!live) return;
        if (e instanceof ApiError && e.status === 401) onExpired();
        else setError("Could not load your data. Try again later.");
      });
    return () => {
      live = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const refetchConsents = useCallback(async () => {
    try {
      const [c, a] = await Promise.all([api.consents(), api.auditMine()]);
      setConsents(c);
      setLog(a);
    } catch (e) {
      if (e instanceof ApiError && e.status === 401) onExpired();
      else throw e;
    }
  }, [onExpired]);

  const download = async () => {
    try {
      const data = await api.exportData();
      const blob = new Blob([JSON.stringify(data, null, 2)], { type: "application/json" });
      const url = URL.createObjectURL(blob);
      const a = document.createElement("a");
      a.href = url;
      a.download = "my-data.json";
      a.click();
      URL.revokeObjectURL(url);
    } catch (e) {
      if (e instanceof ApiError && e.status === 401) onExpired();
      else setError("Could not export your data. Try again later.");
    }
  };

  return (
    <>
      {error && <p role="alert" className="alert">{error}</p>}
      {loaded && (
        <>
          <section>
            <h2>My results</h2>
            <ResultsTable results={results} />
          </section>
          <section>
            <h2>Sharing and consent</h2>
            <ConsentPanel clinicians={clinicians} consents={consents} onChanged={refetchConsents} onExpired={onExpired} />
          </section>
          <section>
            <h2>Who looked at my data</h2>
            {log.length === 0 ? (
              <p>No access recorded yet.</p>
            ) : (
              <table>
                <thead>
                  <tr>
                    <th>Time</th>
                    <th>Actor role</th>
                    <th>Action</th>
                    <th>Outcome</th>
                  </tr>
                </thead>
                <tbody>
                  {log.map((e) => (
                    <tr key={e.id}>
                      <td>{formatTime(e.at)}</td>
                      <td>{e.actorRole}</td>
                      <td>{e.action}</td>
                      <td>{e.outcome === "denied" ? "denied" : "allowed"}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          </section>
          <section>
            <h2>My data</h2>
            <button onClick={download}>Download my data (JSON)</button>
          </section>
        </>
      )}
    </>
  );
}
