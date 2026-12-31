import type { Observation } from "../../src/gateway";
import { summarize, trend } from "../../src/results";

interface Fields {
  loinc?: string;
  value?: number;
  unit?: string;
  flag?: string;
  status?: string;
  effective?: string;
  patient?: string;
}

function obs(id: string, f: Fields = {}): Observation {
  return {
    resourceType: "Observation",
    id,
    status: f.status ?? "final",
    code: { coding: [{ code: f.loinc ?? "718-7", display: "Hemoglobin" }] },
    subject: { reference: `Patient/${f.patient ?? "p1"}` },
    effectiveDateTime: f.effective ?? "2026-12-01T10:00:00Z",
    valueQuantity: { value: f.value ?? 10, unit: f.unit ?? "g/dL" },
    interpretation: f.flag ? [{ coding: [{ code: f.flag }] }] : undefined,
  };
}

describe("results", () => {
  it("drops cancelled and entered-in-error observations", () => {
    const summary = summarize("p1", [
      obs("a"),
      obs("b", { status: "cancelled" }),
      obs("c", { status: "entered-in-error", effective: "2026-12-03T10:00:00Z" }),
    ]);
    expect(summary.resultCount).toBe(1);
  });

  it("counts HH, LL and AA as critical", () => {
    const summary = summarize("p1", [
      obs("a", { loinc: "1-1", flag: "HH" }),
      obs("b", { loinc: "2-2", flag: "LL" }),
      obs("c", { loinc: "3-3", flag: "AA" }),
      obs("d", { loinc: "4-4", flag: "H" }),
    ]);
    expect(summary.criticalCount).toBe(3);
    expect(summary.abnormalCount).toBe(4);
  });

  it("does not count a normal flag as abnormal", () => {
    const summary = summarize("p1", [obs("a", { loinc: "1-1", flag: "N" }), obs("b", { loinc: "2-2" })]);
    expect(summary.abnormalCount).toBe(0);
  });

  it("orders points by instant, not by the timestamp string", () => {
    // "b" is 18:00Z and "a" is 20:00Z: both the strings and the ids sort the other way.
    const result = trend("p1", "718-7", [
      obs("a", { value: 2, effective: "2026-12-01T20:00:00Z" }),
      obs("b", { value: 1, effective: "2026-12-01T23:00:00+05:00" }),
    ]);
    expect(result?.points.map((p) => p.value)).toEqual([1, 2]);
  });

  it("orders an unparseable time as a missing one, whatever the input order", () => {
    const a = obs("a", { value: 2, effective: "2026-12-05T10:00:00Z" });
    const b = obs("b", { value: 3, effective: "2026-13-99" });
    const c = obs("c", { value: 1, effective: "2026-12-01T10:00:00Z" });
    for (const input of [[c, a, b], [a, c, b], [a, b, c]]) {
      const result = trend("p1", "718-7", input);
      expect(result?.points.map((p) => p.value)).toEqual([3, 1, 2]);
      expect(result?.delta).toBe(1);
    }
  });

  it("replaces a result with its correction at the same instant", () => {
    for (const status of ["corrected", "amended"]) {
      const summary = summarize("p1", [
        obs("MSG8-1-1", { value: 12, effective: "2026-11-30T10:00:00Z" }),
        obs("MSG10-1-1", { value: 13, status, effective: "2026-12-01T10:00:00Z" }),
        // The same instant written with another offset.
        obs("MSG9-1-1", { value: 10.9, effective: "2026-12-01T07:00:00-03:00" }),
      ]);
      expect(summary.resultCount).toBe(2);
      expect(summary.analytes[0]).toMatchObject({ latest: { value: 13 }, previous: { value: 12 }, delta: 1 });
    }
  });

  it("keeps both undated results, the corrected one last", () => {
    for (const effective of ["", "2026-13-99"]) {
      const result = trend("p1", "718-7", [
        obs("a", { value: 2, status: "corrected", effective }),
        obs("b", { value: 1, effective }),
      ]);
      expect(result?.points.map((p) => p.value)).toEqual([1, 2]);
    }
  });

  it("retracts the results of an entered-in-error code and instant", () => {
    const earlier = obs("M0", { value: 9, effective: "2026-11-30T10:00:00Z" });
    const result = obs("M1", { value: 10 });
    const retraction = obs("M2", { value: 10, status: "entered-in-error", effective: "2026-12-01T07:00:00-03:00" });
    expect(trend("p1", "718-7", [result, retraction])).toBeNull();
    const summary = summarize("p1", [earlier, result, retraction]);
    expect(summary.resultCount).toBe(1);
    expect(summary.analytes[0].latest.value).toBe(9);
  });

  it("keeps a correction in a retracted slot", () => {
    const summary = summarize("p1", [
      obs("M1", { value: 10 }),
      obs("M2", { value: 10, status: "entered-in-error" }),
      obs("M3", { value: 11, status: "corrected" }),
    ]);
    expect(summary.resultCount).toBe(1);
    expect(summary.analytes[0].latest.value).toBe(11);
  });

  it("retracts nothing for an undated or cancelled observation", () => {
    const undated = summarize("p1", [
      obs("M1", { effective: "" }),
      obs("M2", { status: "entered-in-error", effective: "" }),
    ]);
    expect(undated.resultCount).toBe(1);
    const cancelled = summarize("p1", [obs("M1"), obs("M2", { status: "cancelled" })]);
    expect(cancelled.resultCount).toBe(1);
  });

  it("keeps the later of two corrections by the number in its id", () => {
    const older = obs("M9-1-1", { value: 10, status: "corrected" });
    const newer = obs("M10-1-1", { value: 11, status: "corrected" });
    for (const input of [[older, newer], [newer, older]]) {
      expect(summarize("p1", input).analytes[0].latest.value).toBe(11);
    }
  });

  it("orders ids that are not strings", () => {
    const numbered = [2, 1].map((id) => ({ ...obs("x", { value: id }), id: id as unknown as string }));
    expect(trend("p1", "718-7", numbered)?.points.map((p) => p.value)).toEqual([1, 2]);
  });

  it("ignores another patient's observations", () => {
    const summary = summarize("p1", [obs("a"), obs("b", { patient: "p2" })]);
    expect(summary.resultCount).toBe(1);
  });

  it("gives no delta across different units", () => {
    const summary = summarize("p1", [
      obs("a", { value: 109, unit: "g/L", effective: "2026-12-01T10:00:00Z" }),
      obs("b", { value: 11.8, effective: "2026-12-02T10:00:00Z" }),
    ]);
    expect(summary.analytes[0].delta).toBeNull();
    expect(summary.analytes[0].direction).toBeNull();
  });

  it("rounds the delta (11.8 - 10.9 is 0.9)", () => {
    const summary = summarize("p1", [
      obs("a", { value: 10.9, effective: "2026-12-01T10:00:00Z" }),
      obs("b", { value: 11.8, effective: "2026-12-02T10:00:00Z" }),
    ]);
    expect(summary.analytes[0].delta).toBe(0.9);
  });

  it("builds a trend with its latest change", () => {
    const result = trend("p1", "718-7", [
      obs("a", { value: 12, effective: "2026-12-01T10:00:00Z" }),
      obs("b", { value: 11, effective: "2026-12-02T10:00:00Z" }),
      obs("c", { loinc: "1-1" }),
    ]);
    expect(result).toMatchObject({ unit: "g/dL", delta: -1, direction: "down" });
    expect(result?.points).toHaveLength(2);
    expect(trend("p1", "2-2", [obs("a")])).toBeNull();
  });
});
