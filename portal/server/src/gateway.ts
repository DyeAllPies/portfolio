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

export interface FhirGateway {
  observationsFor(patientId: string): Promise<Observation[]>;
}

export class GatewayError extends Error {
  constructor(message: string) {
    super(message);
    this.name = "GatewayError";
  }
}

export class HttpGateway implements FhirGateway {
  constructor(private readonly baseUrl: string) {}

  async observationsFor(patientId: string): Promise<Observation[]> {
    const url = `${this.baseUrl.replace(/\/+$/, "")}/fhir/Observation?patient=${encodeURIComponent(patientId)}`;
    let res: Response;
    try {
      res = await fetch(url, { signal: AbortSignal.timeout(5000), headers: { accept: "application/fhir+json" } });
    } catch (e) {
      throw new GatewayError(`The gateway is not reachable (${(e as Error).name}).`);
    }
    if (!res.ok) throw new GatewayError(`The gateway answered ${res.status}.`);
    try {
      const bundle = (await res.json()) as { entry?: { resource?: Observation }[] };
      return (bundle.entry ?? []).flatMap((e) => (e.resource ? [e.resource] : []));
    } catch {
      throw new GatewayError("The gateway answer was not a FHIR bundle.");
    }
  }
}
