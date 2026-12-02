import { startAuthentication, startRegistration, browserSupportsWebAuthn } from "@simplewebauthn/browser";
import { ApiError } from "./api";
import { enrol, passkeyMessage, passkeysSupported, signIn } from "./passkey";
import { clinicianUser, mockFetch, patientUser } from "./test/mockFetch";

vi.mock("@simplewebauthn/browser", () => ({
  startAuthentication: vi.fn(),
  startRegistration: vi.fn(),
  browserSupportsWebAuthn: vi.fn(),
}));

describe("passkey", () => {
  it("passkey (a) signIn runs options, the browser API with optionsJSON, then verify", async () => {
    const options = { challenge: "abc" };
    const assertion = { id: "cred-1", type: "public-key" };
    vi.mocked(startAuthentication).mockResolvedValue(assertion as never);
    const fetchMock = mockFetch({
      "POST /api/auth/login/options": { body: { challengeId: "ch-1", options } },
      "POST /api/auth/login/verify": { body: { user: patientUser } },
    });
    const user = await signIn();
    expect(startAuthentication).toHaveBeenCalledWith({ optionsJSON: options });
    expect(fetchMock.mock.calls[1][1]?.body).toBe(JSON.stringify({ challengeId: "ch-1", response: assertion }));
    expect(user).toEqual(patientUser);
  });

  it("passkey (b) enrol does the same on the register pair", async () => {
    const options = { challenge: "def" };
    const attestation = { id: "cred-2", type: "public-key" };
    vi.mocked(startRegistration).mockResolvedValue(attestation as never);
    const fetchMock = mockFetch({
      "POST /api/auth/register/options": { body: { challengeId: "ch-2", options } },
      "POST /api/auth/register/verify": { status: 201, body: { user: clinicianUser } },
    });
    const user = await enrol("drsilva", "code-1");
    expect(fetchMock.mock.calls[0][1]?.body).toBe(JSON.stringify({ username: "drsilva", enrolmentCode: "code-1" }));
    expect(startRegistration).toHaveBeenCalledWith({ optionsJSON: options });
    expect(fetchMock.mock.calls[1][1]?.body).toBe(JSON.stringify({ challengeId: "ch-2", response: attestation }));
    expect(user).toEqual(clinicianUser);
  });

  it("passkey (c) passkeyMessage maps 401, 403, NotAllowedError and the fallback", () => {
    expect(passkeyMessage(new ApiError(401, "Sign-in failed"))).toBe("Sign-in failed. Try again or enrol a passkey first.");
    expect(passkeyMessage(new ApiError(403, "Not allowed"))).toBe(
      "Not allowed. Check the username and enrolment code; a passkey may already exist.",
    );
    expect(passkeyMessage(new DOMException("x", "NotAllowedError"))).toBe("The passkey request was cancelled or timed out.");
    expect(passkeyMessage(new ApiError(500, "boom"))).toBe("Something went wrong. Try again.");
    expect(passkeyMessage("odd")).toBe("Something went wrong. Try again.");
  });

  it("passkey (d) passkeysSupported reflects the browser", () => {
    vi.mocked(browserSupportsWebAuthn).mockReturnValue(true);
    expect(passkeysSupported()).toBe(true);
    vi.mocked(browserSupportsWebAuthn).mockReturnValue(false);
    expect(passkeysSupported()).toBe(false);
  });
});
