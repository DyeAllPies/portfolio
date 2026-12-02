import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { browserSupportsWebAuthn, startAuthentication, startRegistration } from "@simplewebauthn/browser";
import { mockFetch, patientUser } from "../test/mockFetch";
import { SignIn } from "./SignIn";

vi.mock("@simplewebauthn/browser", () => ({
  startAuthentication: vi.fn(),
  startRegistration: vi.fn(),
  browserSupportsWebAuthn: vi.fn(),
}));

const loginRoutes = {
  "POST /api/auth/login/options": { body: { challengeId: "ch-1", options: {} } },
  "POST /api/auth/login/verify": { body: { user: patientUser } },
};

beforeEach(() => {
  vi.mocked(browserSupportsWebAuthn).mockReturnValue(true);
});

describe("SignIn", () => {
  it("SignIn (a) the passkey button runs signIn and calls onSignedIn with the user", async () => {
    vi.mocked(startAuthentication).mockResolvedValue({ id: "cred-1" } as never);
    mockFetch(loginRoutes);
    const onSignedIn = vi.fn();
    render(<SignIn onSignedIn={onSignedIn} />);
    expect(screen.getByRole("heading", { name: "Sign in" })).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Sign in with a passkey" }));
    await waitFor(() => expect(onSignedIn).toHaveBeenCalledWith(patientUser));
  });

  it("SignIn (b) the enrolment form submits the typed username and code", async () => {
    vi.mocked(startRegistration).mockResolvedValue({ id: "cred-2" } as never);
    const fetchMock = mockFetch({
      "POST /api/auth/register/options": { body: { challengeId: "ch-2", options: {} } },
      "POST /api/auth/register/verify": { status: 201, body: { user: patientUser } },
    });
    const onSignedIn = vi.fn();
    render(<SignIn onSignedIn={onSignedIn} />);
    await userEvent.type(screen.getByLabelText("Username"), "alpha");
    await userEvent.type(screen.getByLabelText("Enrolment code"), "demo-code");
    await userEvent.click(screen.getByRole("button", { name: "Create passkey" }));
    await waitFor(() => expect(onSignedIn).toHaveBeenCalledWith(patientUser));
    expect(fetchMock.mock.calls[0][1]?.body).toBe(JSON.stringify({ username: "alpha", enrolmentCode: "demo-code" }));
  });

  it("SignIn (c) a cancelled passkey shows the cancelled message and does not sign in", async () => {
    vi.mocked(startAuthentication).mockRejectedValue(new DOMException("x", "NotAllowedError"));
    mockFetch(loginRoutes);
    const onSignedIn = vi.fn();
    render(<SignIn onSignedIn={onSignedIn} />);
    await userEvent.click(screen.getByRole("button", { name: "Sign in with a passkey" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("The passkey request was cancelled or timed out.");
    expect(onSignedIn).not.toHaveBeenCalled();
    expect(screen.getByRole("button", { name: "Sign in with a passkey" })).toBeEnabled();
  });

  it("SignIn (d) an unsupported browser disables both buttons and says so", () => {
    vi.mocked(browserSupportsWebAuthn).mockReturnValue(false);
    render(<SignIn onSignedIn={vi.fn()} />);
    expect(screen.getByRole("alert")).toHaveTextContent("This browser does not support passkeys.");
    expect(screen.getByRole("button", { name: "Sign in with a passkey" })).toBeDisabled();
    expect(screen.getByRole("button", { name: "Create passkey" })).toBeDisabled();
  });

  it("SignIn (e) both buttons are disabled while a request is pending", async () => {
    vi.mocked(startAuthentication).mockReturnValue(new Promise(() => {}));
    mockFetch(loginRoutes);
    render(<SignIn onSignedIn={vi.fn()} />);
    await userEvent.click(screen.getByRole("button", { name: "Sign in with a passkey" }));
    await waitFor(() => expect(screen.getByRole("button", { name: "Sign in with a passkey" })).toBeDisabled());
    expect(screen.getByRole("button", { name: "Create passkey" })).toBeDisabled();
  });
});
