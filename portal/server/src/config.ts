export interface Config {
  port: number;
  gatewayUrl: string;
  rpId: string;
  rpOrigin: string;
  rpName: string;
  enrolCode: string;
  webDist: string | undefined;
  sessionTtlMin: number;
  testReset: boolean;
}

function positive(raw: string | undefined, fallback: number): number {
  const n = Number(raw);
  return raw !== undefined && raw !== "" && Number.isFinite(n) && n > 0 ? n : fallback;
}

function text(raw: string | undefined, fallback: string): string {
  return raw === undefined || raw === "" ? fallback : raw;
}

export function loadConfig(env: Record<string, string | undefined>): Config {
  return {
    port: positive(env.PORT, 3000),
    gatewayUrl: text(env.GATEWAY_URL, "http://localhost:8080").replace(/\/+$/, ""),
    rpId: text(env.RP_ID, "localhost"),
    rpOrigin: text(env.RP_ORIGIN, "http://localhost:3000"),
    rpName: text(env.RP_NAME, "Lab portal"),
    enrolCode: text(env.ENROL_CODE, "synthetic-demo-code"),
    webDist: text(env.WEB_DIST, "") || undefined,
    sessionTtlMin: positive(env.SESSION_TTL_MIN, 30),
    testReset: env.PORTAL_TEST_RESET === "1",
  };
}
