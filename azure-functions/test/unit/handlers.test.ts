import { createServer } from "node:http";
import type { AddressInfo } from "node:net";
import { HttpRequest } from "@azure/functions";
import { type FhirGateway, HttpGateway, type Observation } from "../../src/gateway";
import { healthHandler, summaryHandler, trendHandler } from "../../src/handlers";

const request = (params: Record<string, string>) =>
  new HttpRequest({ method: "GET", url: "http://localhost/api/x", params });

function fake(observations: Observation[] = [], up = true) {
  const calls: string[] = [];
  const gateway: FhirGateway = {
    observationsFor: async (id) => {
      calls.push(id);
      return observations;
    },
    healthy: async () => up,
  };
  return { gateway, calls };
}

const one: Observation = {
  id: "a",
  status: "final",
  code: { coding: [{ code: "718-7", display: "Hemoglobin" }] },
  subject: { reference: "Patient/p1" },
  valueQuantity: { value: 11, unit: "g/dL" },
};

async function closedPort(): Promise<string> {
  const server = createServer();
  await new Promise<void>((resolve) => server.listen(0, "127.0.0.1", resolve));
  const { port } = server.address() as AddressInfo;
  await new Promise((resolve) => server.close(resolve));
  return `http://127.0.0.1:${port}`;
}

describe("handlers", () => {
  it("answers 400 for a patient id outside the FHIR alphabet", async () => {
    const { gateway, calls } = fake();
    const response = await summaryHandler(gateway)(request({ patientId: "a_b" }));
    expect(response.status).toBe(400);
    expect(response.jsonBody.error.code).toBe("invalid_patient_id");
    expect(calls).toEqual([]);
  });

  it("answers 400 for a malformed LOINC code", async () => {
    const { gateway, calls } = fake();
    const response = await trendHandler(gateway)(request({ patientId: "p1", loinc: "abc" }));
    expect(response.status).toBe(400);
    expect(response.jsonBody.error.code).toBe("invalid_loinc");
    expect(calls).toEqual([]);
  });

  it("maps an unreachable gateway to 503", async () => {
    const gateway = new HttpGateway(await closedPort());
    const response = await summaryHandler(gateway)(request({ patientId: "p1" }));
    expect(response.status).toBe(503);
    expect(response.jsonBody.error.code).toBe("gateway_unreachable");
  });

  it("answers 404 for a patient with no results", async () => {
    const response = await summaryHandler(fake().gateway)(request({ patientId: "p1" }));
    expect(response.status).toBe(404);
    expect(response.jsonBody.error.code).toBe("no_results");
  });

  it("answers a summary and a trend", async () => {
    const { gateway } = fake([one]);
    const summary = await summaryHandler(gateway)(request({ patientId: "p1" }));
    expect(summary.status).toBe(200);
    expect(summary.jsonBody).toMatchObject({ patientId: "p1", resultCount: 1, analyteCount: 1 });
    const result = await trendHandler(gateway)(request({ patientId: "p1", loinc: "718-7" }));
    expect(result.status).toBe(200);
    expect(result.jsonBody).toMatchObject({ loinc: "718-7", delta: null, direction: null });
    const none = await trendHandler(gateway)(request({ patientId: "p1", loinc: "1-1" }));
    expect(none.status).toBe(404);
  });

  it("reports health up and down", async () => {
    const up = await healthHandler(fake().gateway)(request({}));
    expect(up).toEqual({ status: 200, jsonBody: { status: "ok", gateway: "up" } });
    const down = await healthHandler(fake([], false).gateway)(request({}));
    expect(down).toEqual({ status: 503, jsonBody: { status: "degraded", gateway: "down" } });
  });
});
