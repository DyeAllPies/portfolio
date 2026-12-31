/** HTTP handlers as factories over a gateway, so tests need no Functions host. */
import type { HttpRequest, HttpResponseInit } from "@azure/functions";
import { type FhirGateway, GatewayError, type Observation } from "./gateway";
import { summarize, trend } from "./results";

export type Handler = (request: HttpRequest) => Promise<HttpResponseInit>;

const PATIENT_ID = /^[A-Za-z0-9.-]{1,64}$/;
const LOINC = /^\d{1,7}-\d$/;
const STATUS = { unreachable: 503, bad_response: 502 } as const;
const CODE = { unreachable: "gateway_unreachable", bad_response: "gateway_bad_response" } as const;

const error = (status: number, code: string, message: string): HttpResponseInit => ({
  status,
  jsonBody: { error: { code, message } },
});

const invalidPatientId = () => error(400, "invalid_patient_id", "The patient id is not a FHIR id.");

async function withObservations(
  gateway: FhirGateway,
  patientId: string,
  respond: (observations: Observation[]) => HttpResponseInit,
): Promise<HttpResponseInit> {
  let observations: Observation[];
  try {
    observations = await gateway.observationsFor(patientId);
  } catch (e) {
    if (e instanceof GatewayError) return error(STATUS[e.kind], CODE[e.kind], e.message);
    throw e;
  }
  return respond(observations);
}

export function healthHandler(gateway: FhirGateway): Handler {
  return async () =>
    (await gateway.healthy())
      ? { status: 200, jsonBody: { status: "ok", gateway: "up" } }
      : { status: 503, jsonBody: { status: "degraded", gateway: "down" } };
}

export function summaryHandler(gateway: FhirGateway): Handler {
  return async (request) => {
    const patientId = request.params.patientId ?? "";
    if (!PATIENT_ID.test(patientId)) return invalidPatientId();
    return withObservations(gateway, patientId, (observations) => {
      const summary = summarize(patientId, observations);
      const { analytes } = summary;
      if (analytes.length === 0) return error(404, "no_results", "No results for this patient.");
      return { status: 200, jsonBody: summary };
    });
  };
}

export function trendHandler(gateway: FhirGateway): Handler {
  return async (request) => {
    const patientId = request.params.patientId ?? "";
    const loinc = request.params.loinc ?? "";
    if (!PATIENT_ID.test(patientId)) return invalidPatientId();
    if (!LOINC.test(loinc)) return error(400, "invalid_loinc", "The code is not a LOINC code.");
    return withObservations(gateway, patientId, (observations) => {
      const result = trend(patientId, loinc, observations);
      return result
        ? { status: 200, jsonBody: result }
        : error(404, "no_results", "No results for this patient and code.");
    });
  };
}
