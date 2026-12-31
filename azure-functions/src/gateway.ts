/** HTTP client over the gateway's FHIR API. */

export interface Observation {
  resourceType?: string;
  id?: string;
  status?: string;
  code?: { coding?: { system?: string; code?: string; display?: string }[]; text?: string };
  subject?: { reference?: string };
  effectiveDateTime?: string;
  valueQuantity?: { value?: number; unit?: string };
  valueString?: string;
  valueCodeableConcept?: { text?: string; coding?: { display?: string }[] };
  interpretation?: { coding?: { code?: string }[] }[];
  referenceRange?: { low?: { value?: number }; high?: { value?: number } }[];
}

interface Bundle {
  resourceType?: string;
  entry?: ({ resource?: Observation } | null)[];
}

export interface FhirGateway {
  observationsFor(patientId: string): Promise<Observation[]>;
  healthy(): Promise<boolean>;
}

export type GatewayErrorKind = "unreachable" | "bad_response";

export class GatewayError extends Error {
  constructor(
    readonly kind: GatewayErrorKind,
    message: string,
  ) {
    super(message);
    this.name = "GatewayError";
  }
}

const MESSAGES: Record<GatewayErrorKind, string> = {
  unreachable: "The gateway is not reachable.",
  bad_response: "The gateway answer was not a FHIR bundle.",
};

/** The abort is a DOMException, which fails `instanceof Error` across realms, so read the name. */
export function isAbort(e: unknown): boolean {
  const name = (e as { name?: string } | null)?.name;
  return name === "TimeoutError" || name === "AbortError";
}

export class HttpGateway implements FhirGateway {
  constructor(
    private readonly baseUrl: string,
    private readonly timeoutMs = 5000,
  ) {}

  async observationsFor(patientId: string): Promise<Observation[]> {
    const url = `${this.baseUrl}/fhir/Observation?patient=${encodeURIComponent(patientId)}`;
    let res: Response;
    try {
      res = await fetch(url, {
        signal: AbortSignal.timeout(this.timeoutMs),
        headers: { accept: "application/fhir+json" },
      });
    } catch {
      throw new GatewayError("unreachable", MESSAGES.unreachable);
    }
    if (!res.ok) throw new GatewayError("bad_response", `The gateway answered ${res.status}.`);
    let body: Bundle | null;
    try {
      body = (await res.json()) as Bundle | null;
    } catch (e) {
      const kind = isAbort(e) ? "unreachable" : "bad_response";
      throw new GatewayError(kind, MESSAGES[kind]);
    }
    if (body?.resourceType !== "Bundle") throw new GatewayError("bad_response", "The gateway answer was not a FHIR bundle.");
    const entries = body?.entry ?? [];
    if (!Array.isArray(entries)) throw new GatewayError("bad_response", MESSAGES.bad_response);
    return entries.flatMap((e) => (e?.resource ? [e.resource] : []));
  }

  async healthy(): Promise<boolean> {
    try {
      const res = await fetch(`${this.baseUrl}/health`, { signal: AbortSignal.timeout(this.timeoutMs) });
      await res.body?.cancel();
      return res.ok;
    } catch {
      return false;
    }
  }
}
