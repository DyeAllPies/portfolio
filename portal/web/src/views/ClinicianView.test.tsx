import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { mockFetch, results } from "../test/mockFetch";
import { ClinicianView } from "./ClinicianView";

const patients = [
  { patientId: "p-alpha", displayName: "Alpha Patient (synthetic)", consentId: "c-1", grantedAt: "2026-03-02T10:00:00Z" },
  { patientId: "p-beta", displayName: "Beta Patient (synthetic)", consentId: "c-2", grantedAt: "2026-03-02T11:00:00Z" },
];

describe("ClinicianView", () => {
  it("ClinicianView (a) an empty list shows the empty message", async () => {
    mockFetch({ "GET /api/patients": { body: [] } });
    render(<ClinicianView onExpired={vi.fn()} />);
    expect(await screen.findByText("No patients have shared their results with you.")).toBeInTheDocument();
  });

  it("ClinicianView (b) picking a patient fetches and shows that patient's results", async () => {
    mockFetch({
      "GET /api/patients": { body: patients },
      "GET /api/patients/p-alpha/results": { body: { patientId: "p-alpha", displayName: "Alpha Patient (synthetic)", results } },
    });
    render(<ClinicianView onExpired={vi.fn()} />);
    await userEvent.click(await screen.findByRole("button", { name: "Alpha Patient (synthetic)" }));
    expect(await screen.findByRole("heading", { name: "Results for Alpha Patient (synthetic)" })).toBeInTheDocument();
    expect(screen.getByText("Potassium")).toBeInTheDocument();
  });

  it("ClinicianView (c) a 403 on results shows Access withdrawn and drops the patient", async () => {
    mockFetch({
      "GET /api/patients": { body: patients },
      "GET /api/patients/p-alpha/results": { status: 403, body: { error: "No active consent" } },
    });
    render(<ClinicianView onExpired={vi.fn()} />);
    await userEvent.click(await screen.findByRole("button", { name: "Alpha Patient (synthetic)" }));
    expect(await screen.findByRole("alert")).toHaveTextContent(
      "Access withdrawn: this patient no longer shares their results with you.",
    );
    expect(screen.queryByRole("button", { name: "Alpha Patient (synthetic)" })).toBeNull();
    expect(screen.getByRole("button", { name: "Beta Patient (synthetic)" })).toBeInTheDocument();
  });

  it("ClinicianView (d) a 401 calls onExpired, on load and on a results call", async () => {
    mockFetch({ "GET /api/patients": { status: 401, body: { error: "Sign in required" } } });
    const first = vi.fn();
    render(<ClinicianView onExpired={first} />);
    await waitFor(() => expect(first).toHaveBeenCalled());

    mockFetch({
      "GET /api/patients": { body: patients },
      "GET /api/patients/p-alpha/results": { status: 401, body: { error: "Sign in required" } },
    });
    const second = vi.fn();
    render(<ClinicianView onExpired={second} />);
    await userEvent.click((await screen.findAllByRole("button", { name: "Alpha Patient (synthetic)" }))[0]);
    await waitFor(() => expect(second).toHaveBeenCalled());
  });

  it("ClinicianView (e) other failures show an alert", async () => {
    mockFetch({ "GET /api/patients": { status: 502, body: { error: "gateway" } } });
    const { unmount } = render(<ClinicianView onExpired={vi.fn()} />);
    expect(await screen.findByRole("alert")).toBeInTheDocument();
    unmount();

    mockFetch({
      "GET /api/patients": { body: patients },
      "GET /api/patients/p-alpha/results": { status: 502, body: { error: "gateway" } },
    });
    render(<ClinicianView onExpired={vi.fn()} />);
    await userEvent.click(await screen.findByRole("button", { name: "Alpha Patient (synthetic)" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("Could not load these results");
    expect(screen.getByRole("button", { name: "Alpha Patient (synthetic)" })).toBeInTheDocument();
  });

  /** fetch where each results call stays pending until the test settles it. */
  function pendingResults() {
    const settle: Record<string, (r: Response) => void> = {};
    vi.stubGlobal(
      "fetch",
      vi.fn((url: string) => {
        if (url === "/api/patients") return Promise.resolve(new Response(JSON.stringify(patients)));
        return new Promise<Response>((resolve) => {
          settle[url] = resolve;
        });
      }),
    );
    const body = (name: string) =>
      new Response(JSON.stringify({ patientId: "x", displayName: name, results }));
    return { settle, body };
  }

  it("ClinicianView (f) a late response for an earlier pick does not replace the latest pick", async () => {
    const { settle, body } = pendingResults();
    render(<ClinicianView onExpired={vi.fn()} />);
    await userEvent.click(await screen.findByRole("button", { name: "Alpha Patient (synthetic)" }));
    await userEvent.click(screen.getByRole("button", { name: "Beta Patient (synthetic)" }));
    settle["/api/patients/p-beta/results"](body("Beta Patient (synthetic)"));
    expect(await screen.findByRole("heading", { name: "Results for Beta Patient (synthetic)" })).toBeInTheDocument();
    settle["/api/patients/p-alpha/results"](body("Alpha Patient (synthetic)"));
    await new Promise((r) => setTimeout(r, 20));
    expect(screen.getByRole("heading", { name: "Results for Beta Patient (synthetic)" })).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "Results for Alpha Patient (synthetic)" })).toBeNull();
  });

  it("ClinicianView (g) a late 403 for an earlier pick changes nothing for the latest pick", async () => {
    const { settle, body } = pendingResults();
    render(<ClinicianView onExpired={vi.fn()} />);
    await userEvent.click(await screen.findByRole("button", { name: "Alpha Patient (synthetic)" }));
    await userEvent.click(screen.getByRole("button", { name: "Beta Patient (synthetic)" }));
    settle["/api/patients/p-beta/results"](body("Beta Patient (synthetic)"));
    await screen.findByRole("heading", { name: "Results for Beta Patient (synthetic)" });
    settle["/api/patients/p-alpha/results"](new Response(JSON.stringify({ error: "No active consent" }), { status: 403 }));
    await new Promise((r) => setTimeout(r, 20));
    expect(screen.queryByRole("alert")).toBeNull();
    expect(screen.getByRole("heading", { name: "Results for Beta Patient (synthetic)" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Alpha Patient (synthetic)" })).toBeInTheDocument();
  });
});
