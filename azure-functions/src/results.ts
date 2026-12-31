/** Pure summary and trend calculations over the gateway's Observations. */
import type { Observation } from "./gateway";

export type Value = number | string | null;
export type Direction = "up" | "down" | "same" | null;

export interface Latest {
  value: Value;
  unit: string;
  low: number | null;
  high: number | null;
  flag: string | null;
  status: string;
  effective: string | null;
}

export interface Analyte {
  loinc: string;
  test: string;
  latest: Latest;
  previous: { value: Value; unit: string; effective: string | null } | null;
  delta: number | null;
  direction: Direction;
}

export interface Summary {
  patientId: string;
  resultCount: number;
  analyteCount: number;
  abnormalCount: number;
  criticalCount: number;
  analytes: Analyte[];
}

export interface Trend {
  patientId: string;
  loinc: string;
  test: string;
  unit: string;
  points: { effective: string | null; value: Value; flag: string | null; status: string }[];
  delta: number | null;
  direction: Direction;
}

const EXCLUDED = new Set<string>(["cancelled", "entered-in-error"]);
const CRITICAL = new Set<string>(["HH", "LL", "AA"]);
const CORRECTIONS = new Set<string>(["corrected", "amended"]);
const isAbnormal = (flag: string | null): boolean => flag !== null && flag !== "N";
const instant = (effective: string | null): number => (effective ? Date.parse(effective) || 0 : 0);

const loincOf = (o: Observation): string => o.code?.coding?.[0]?.code ?? "";
const testOf = (o: Observation): string => o.code?.coding?.[0]?.display ?? o.code?.text ?? "Unknown test";
const flagOf = (o: Observation): string | null => o.interpretation?.[0]?.coding?.[0]?.code ?? null;
const unitOf = (o: Observation): string => o.valueQuantity?.unit ?? "";
const valueOf = (o: Observation): Value =>
  o.valueQuantity?.value ??
  o.valueString ??
  o.valueCodeableConcept?.text ??
  o.valueCodeableConcept?.coding?.[0]?.display ??
  null;

const correctionRank = (o: Observation): number => (CORRECTIONS.has(o.status ?? "") ? 1 : 0);

/** LOINC code and instant; null for a missing or unparseable time, whose results are never merged. */
const slotOf = (o: Observation): string | null => {
  const at = Date.parse(o.effectiveDateTime ?? "");
  return Number.isNaN(at) ? null : `${loincOf(o)}@${at}`;
};

/**
 * The patient's countable observations, oldest first (by instant, corrections last, then id).
 * A correction replaces the other results of its code and instant. An entered-in-error
 * observation retracts them, except a correction.
 */
function countable(observations: Observation[], patientId: string): Observation[] {
  const own = observations.filter((o) => o.subject?.reference === `Patient/${patientId}` && loincOf(o) !== "");
  const retracted = new Set<string | null>(
    own.filter((o) => o.status === "entered-in-error").map(slotOf).filter((slot) => slot !== null),
  );
  const sorted = own
    .filter((o) => !EXCLUDED.has(o.status ?? ""))
    .filter((o) => correctionRank(o) === 1 || !retracted.has(slotOf(o)))
    .sort(
      (a, b) =>
        instant(a.effectiveDateTime ?? null) - instant(b.effectiveDateTime ?? null) ||
        correctionRank(a) - correctionRank(b) ||
        String(a.id ?? "").localeCompare(String(b.id ?? ""), undefined, { numeric: true }),
    );

  const corrections = new Map<string, Observation>();
  for (const o of sorted) {
    const slot = slotOf(o);
    if (slot !== null && correctionRank(o) === 1) corrections.set(slot, o);
  }
  return sorted.filter((o) => {
    const slot = slotOf(o);
    const correction = slot === null ? undefined : corrections.get(slot);
    return correction === undefined || correction === o;
  });
}

function delta(latest: Value, latestUnit: string, previous: Value, previousUnit: string): number | null {
  if (typeof latest !== "number" || typeof previous !== "number") return null;
  if (latestUnit !== previousUnit) return null;
  return Number((latest - previous).toFixed(6));
}

function change(latest: Observation, previous: Observation | undefined): { delta: number | null; direction: Direction } {
  const d = previous ? delta(valueOf(latest), unitOf(latest), valueOf(previous), unitOf(previous)) : null;
  return { delta: d, direction: d === null ? null : d > 0 ? "up" : d < 0 ? "down" : "same" };
}

export function summarize(patientId: string, observations: Observation[]): Summary {
  const counted = countable(observations, patientId);
  const groups = new Map<string, Observation[]>();
  for (const o of counted) {
    const series = groups.get(loincOf(o));
    if (series) series.push(o);
    else groups.set(loincOf(o), [o]);
  }

  const analytes = [...groups.keys()].sort().map((loinc): Analyte => {
    const series = groups.get(loinc)!;
    const latest = series[series.length - 1];
    const previous = series[series.length - 2];
    const range = latest.referenceRange?.[0];
    return {
      loinc,
      test: testOf(latest),
      latest: {
        value: valueOf(latest),
        unit: unitOf(latest),
        low: range?.low?.value ?? null,
        high: range?.high?.value ?? null,
        flag: flagOf(latest),
        status: latest.status ?? "unknown",
        effective: latest.effectiveDateTime ?? null,
      },
      previous: previous
        ? { value: valueOf(previous), unit: unitOf(previous), effective: previous.effectiveDateTime ?? null }
        : null,
      ...change(latest, previous),
    };
  });

  return {
    patientId,
    resultCount: counted.length,
    analyteCount: analytes.length,
    abnormalCount: analytes.filter((a) => isAbnormal(a.latest.flag)).length,
    criticalCount: analytes.filter((a) => CRITICAL.has(a.latest.flag ?? "")).length,
    analytes,
  };
}

/** Null when the patient has nothing countable for this LOINC code. */
export function trend(patientId: string, loinc: string, observations: Observation[]): Trend | null {
  const series = countable(observations, patientId).filter((o) => loincOf(o) === loinc);
  if (series.length === 0) return null;
  const latest = series[series.length - 1];
  return {
    patientId,
    loinc,
    test: testOf(latest),
    unit: unitOf(latest),
    points: series.map((o) => ({
      effective: o.effectiveDateTime ?? null,
      value: valueOf(o),
      flag: flagOf(o),
      status: o.status ?? "unknown",
    })),
    ...change(latest, series[series.length - 2]),
  };
}
