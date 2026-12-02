import type { FhirGateway, Observation } from "./gateway.js";
import type { Result } from "./types.js";

export function toResult(obs: Observation): Result {
  const coding = obs.code?.coding?.[0];
  const q = obs.valueQuantity;
  const cc = obs.valueCodeableConcept;
  const range = obs.referenceRange?.[0];
  return {
    id: obs.id ?? "",
    test: coding?.display ?? obs.code?.text ?? "Unknown test",
    loinc: coding?.code ?? null,
    value: q?.value ?? obs.valueString ?? cc?.text ?? cc?.coding?.[0]?.display ?? null,
    unit: q?.unit ?? "",
    low: range?.low?.value ?? null,
    high: range?.high?.value ?? null,
    flag: obs.interpretation?.[0]?.coding?.[0]?.code ?? null,
    status: obs.status ?? "unknown",
    effective: obs.effectiveDateTime ?? null,
  };
}

export async function resultsFor(gateway: FhirGateway, patientId: string): Promise<Result[]> {
  const observations = await gateway.observationsFor(patientId);
  return observations.filter((o) => o.subject?.reference === `Patient/${patientId}`).map(toResult);
}
