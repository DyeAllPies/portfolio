import { useEffect, useRef, useState } from "react";
import { api, ApiError } from "../api";
import type { PatientSummary, Result } from "../types";
import { ResultsTable } from "./ResultsTable";

export function ClinicianView({ onExpired }: { onExpired: () => void }) {
  const [patients, setPatients] = useState<PatientSummary[] | null>(null);
  const [selected, setSelected] = useState<{ name: string; results: Result[] } | null>(null);
  const [error, setError] = useState<string | null>(null);
  const latestOpen = useRef(0);

  useEffect(() => {
    let live = true;
    api
      .patients()
      .then((p) => live && setPatients(p))
      .catch((e) => {
        if (!live) return;
        if (e instanceof ApiError && e.status === 401) onExpired();
        else setError("Could not load your patients. Try again later.");
      });
    return () => {
      live = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const open = async (p: PatientSummary) => {
    setError(null);
    const mine = ++latestOpen.current;
    try {
      const r = await api.patientResults(p.patientId);
      if (mine !== latestOpen.current) return;
      setSelected({ name: r.displayName, results: r.results });
    } catch (e) {
      if (mine !== latestOpen.current) return;
      if (e instanceof ApiError && e.status === 401) onExpired();
      else if (e instanceof ApiError && e.status === 403) {
        setError("Access withdrawn: this patient no longer shares their results with you.");
        setSelected(null);
        setPatients((list) => (list ?? []).filter((x) => x.patientId !== p.patientId));
      } else setError("Could not load these results. Try again later.");
    }
  };

  return (
    <>
      <h1>My patients</h1>
      {error && <p role="alert" className="alert">{error}</p>}
      {patients && patients.length === 0 && <p>No patients have shared their results with you.</p>}
      {patients && patients.length > 0 && (
        <ul className="plain">
          {patients.map((p) => (
            <li key={p.patientId}>
              <button onClick={() => open(p)}>{p.displayName}</button>
            </li>
          ))}
        </ul>
      )}
      {selected && (
        <section>
          <h2>Results for {selected.name}</h2>
          <ResultsTable results={selected.results} />
        </section>
      )}
    </>
  );
}
