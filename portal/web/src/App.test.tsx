import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { browserSupportsWebAuthn, startAuthentication } from "@simplewebauthn/browser";
import { App } from "./App";
import { adminUser, calls, clinicianUser, mockFetch, patientUser, results, clinicians } from "./test/mockFetch";

vi.mock("@simplewebauthn/browser", () => ({
  startAuthentication: vi.fn(),
  startRegistration: vi.fn(),
  browserSupportsWebAuthn: vi.fn(),
}));

const unauth = { status: 401, body: { error: "Sign in required" } };
const patientRoutes = {
  "GET /api/me": { body: patientUser },
  "GET /api/results": { body: { patientId: "p-alpha", results } },
  "GET /api/consents": { body: [] },
  "GET /api/clinicians": { body: clinicians },
  "GET /api/audit/mine": { body: [] },
  "POST /api/auth/logout": { status: 204 },
};

beforeEach(() => {
  vi.mocked(browserSupportsWebAuthn).mockReturnValue(true);
});

describe("App", () => {
  it("App (a) a 401 on /me shows the sign-in view", async () => {
    mockFetch({ "GET /api/me": unauth });
    render(<App />);
    expect(screen.getByText("Loading...")).toBeInTheDocument();
    expect(await screen.findByRole("heading", { name: "Sign in" })).toBeInTheDocument();
  });

  it("App (a2) a failing /me also falls back to sign-in", async () => {
    mockFetch({ "GET /api/me": { status: 502, body: { error: "gateway" } } });
    render(<App />);
    expect(await screen.findByRole("heading", { name: "Sign in" })).toBeInTheDocument();
  });

  it("App (b) each role gets its own view", async () => {
    mockFetch(patientRoutes);
    const { unmount } = render(<App />);
    expect(await screen.findByRole("heading", { name: "My results" })).toBeInTheDocument();
    expect(screen.getByText("Alpha Patient (synthetic)")).toBeInTheDocument();
    expect(screen.getByText("patient")).toHaveClass("badge");
    unmount();

    mockFetch({ "GET /api/me": { body: clinicianUser }, "GET /api/patients": { body: [] } });
    const second = render(<App />);
    expect(await screen.findByRole("heading", { name: "My patients" })).toBeInTheDocument();
    second.unmount();

    mockFetch({ "GET /api/me": { body: adminUser }, "GET /api/audit": { body: [] } });
    render(<App />);
    expect(await screen.findByRole("heading", { name: "Audit log" })).toBeInTheDocument();
  });

  it("App (c) Sign out posts logout and returns to sign-in, also when logout fails", async () => {
    const fetchMock = mockFetch(patientRoutes);
    const { unmount } = render(<App />);
    await userEvent.click(await screen.findByRole("button", { name: "Sign out" }));
    expect(await screen.findByRole("heading", { name: "Sign in" })).toBeInTheDocument();
    expect(calls(fetchMock)).toContain("POST /api/auth/logout");
    unmount();

    mockFetch({ ...patientRoutes, "POST /api/auth/logout": { status: 500, body: { error: "boom" } } });
    render(<App />);
    await userEvent.click(await screen.findByRole("button", { name: "Sign out" }));
    expect(await screen.findByRole("heading", { name: "Sign in" })).toBeInTheDocument();
  });

  it("App (d) a 401 from a data call shows the session-expired notice on the sign-in view", async () => {
    mockFetch({ ...patientRoutes, "GET /api/results": unauth });
    render(<App />);
    expect(await screen.findByText("Your session expired. Sign in again.")).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Sign in" })).toBeInTheDocument();
  });

  it("App (e) a patient session makes no call to clinician or admin endpoints", async () => {
    const fetchMock = mockFetch(patientRoutes);
    render(<App />);
    await screen.findByRole("heading", { name: "My results" });
    await waitFor(() => expect(calls(fetchMock)).toContain("GET /api/audit/mine"));
    const made = calls(fetchMock);
    expect(made.filter((c) => /\/api\/patients|\/api\/audit$/.test(c))).toEqual([]);
    expect(made.sort()).toEqual(
      [
        "GET /api/me",
        "GET /api/results",
        "GET /api/consents",
        "GET /api/clinicians",
        "GET /api/audit/mine",
      ].sort(),
    );
  });

  it("App (f) signing in swaps the sign-in view for the user's view and clears the notice", async () => {
    vi.mocked(startAuthentication).mockResolvedValue({ id: "cred-1" } as never);
    mockFetch({
      ...patientRoutes,
      "GET /api/me": unauth,
      "POST /api/auth/login/options": { body: { challengeId: "ch-1", options: {} } },
      "POST /api/auth/login/verify": { body: { user: patientUser } },
    });
    render(<App />);
    await userEvent.click(await screen.findByRole("button", { name: "Sign in with a passkey" }));
    expect(await screen.findByRole("heading", { name: "My results" })).toBeInTheDocument();
    expect(screen.queryByText("Your session expired. Sign in again.")).toBeNull();
  });
});
