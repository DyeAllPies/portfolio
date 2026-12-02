import { formatTime } from "./format";

describe("format", () => {
  // A zone far from UTC, so local time and UTC cannot agree by accident.
  beforeAll(() => {
    vi.stubEnv("TZ", "America/Los_Angeles");
  });
  afterAll(() => {
    vi.unstubAllEnvs();
  });

  it("format (a) formatTime renders a valid ISO time as YYYY-MM-DD HH:mm in UTC", () => {
    expect(formatTime("2026-03-01T23:45:10+02:00")).toBe("2026-03-01 21:45");
    expect(formatTime("2026-07-01T03:05:00Z")).toBe("2026-07-01 03:05");
  });

  it("format (b) formatTime renders null and garbage as a dash", () => {
    expect(formatTime(null)).toBe("-");
    expect(formatTime(undefined)).toBe("-");
    expect(formatTime("not a date")).toBe("-");
  });
});
