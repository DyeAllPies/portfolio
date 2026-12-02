import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { Consent } from "../types";
import { audit, calls, clinicians, consent, mockFetch, results } from "../test/mockFetch";
import { PatientView } from "./PatientView";

function baseRoutes(extra: Parameters<typeof mockFetch>[0] = {}) {
  return {
    "GET /api/results": { body: { patientId: "p-alpha", results } },
    "GET /api/consents": { body: [] },
    "GET /api/clinicians": { body: clinicians },
    "GET /api/audit/mine": { body: [] },
    ...extra,
  };
}

describe("PatientView", () => {
  it("PatientView (a) results render with units, ranges and High, Low, Normal badges", async () => {
    mockFetch(baseRoutes());
    render(<PatientView onExpired={vi.fn()} />);
    expect(await screen.findByRole("heading", { name: "My results" })).toBeInTheDocument();
    for (const name of ["Sharing and consent", "Who looked at my data", "My data"]) {
      expect(screen.getByRole("heading", { name })).toBeInTheDocument();
    }
    expect(screen.getByText("5.9 mmol/L")).toBeInTheDocument();
    expect(screen.getByText("3.5 - 5.1")).toBeInTheDocument();
    expect(screen.getByText("High")).toHaveAttribute("data-flag", "H");
    expect(screen.getByText("Low")).toHaveAttribute("data-flag", "L");
    expect(screen.getByText("Normal")).toHaveAttribute("data-flag", "N");
  });

  it("PatientView (b) granting access posts the clinicianId then refetches", async () => {
    let list: Consent[] = [];
    const fetchMock = mockFetch(
      baseRoutes({
        "GET /api/consents": () => ({ body: list }),
        "POST /api/consents": () => {
          list = [consent()];
          return { status: 201, body: list[0] };
        },
      }),
    );
    render(<PatientView onExpired={vi.fn()} />);
    expect(await screen.findByText("No access")).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Grant access to Dr. Silva (synthetic)" }));
    expect(await screen.findByText(/Access granted/)).toBeInTheDocument();
    const post = fetchMock.mock.calls.find(([, i]) => i?.method === "POST");
    expect(post?.[1]?.body).toBe(JSON.stringify({ clinicianId: "u-drsilva" }));
    expect(calls(fetchMock).filter((c) => c === "GET /api/consents")).toHaveLength(2);
  });

  it("PatientView (c) revoking issues DELETE on that consent's id, refetches, then shows No access", async () => {
    let list: Consent[] = [consent({ id: "c-7" })];
    const fetchMock = mockFetch(
      baseRoutes({
        "GET /api/consents": () => ({ body: list }),
        "DELETE /api/consents/c-7": () => {
          list = [consent({ id: "c-7", revokedAt: "2026-03-05T12:00:00Z" })];
          return { body: list[0] };
        },
      }),
    );
    render(<PatientView onExpired={vi.fn()} />);
    expect(await screen.findByText(/Access granted/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Revoke access to Dr. Silva (synthetic)" }));
    expect(await screen.findByText("No access")).toBeInTheDocument();
    expect(calls(fetchMock)).toContain("DELETE /api/consents/c-7");
    expect(calls(fetchMock).filter((c) => c === "GET /api/consents")).toHaveLength(2);
  });

  it("PatientView (d) revoked consents are listed under Past consents and not as active", async () => {
    mockFetch(baseRoutes({ "GET /api/consents": { body: [consent({ revokedAt: "2026-03-05T12:00:00Z" })] } }));
    render(<PatientView onExpired={vi.fn()} />);
    expect(await screen.findByText("No access")).toBeInTheDocument();
    expect(screen.queryByText(/Access granted/)).toBeNull();
    const past = screen.getByRole("heading", { name: "Past consents" }).nextElementSibling as HTMLElement;
    expect(within(past).getByText(/Dr\. Silva \(synthetic\): revoked 2026-03-05 12:00/)).toBeInTheDocument();
  });

  it("PatientView (e) a failed grant shows an alert and re-enables the button", async () => {
    mockFetch(baseRoutes({ "POST /api/consents": { status: 400, body: { error: "clinicianId must name a clinician" } } }));
    render(<PatientView onExpired={vi.fn()} />);
    const button = await screen.findByRole("button", { name: "Grant access to Dr. Silva (synthetic)" });
    await userEvent.click(button);
    expect(await screen.findByRole("alert")).toBeInTheDocument();
    expect(button).toBeEnabled();
  });

  it("PatientView (f) export builds a Blob of the JSON, names it my-data.json and revokes the URL", async () => {
    const data = { subject: { id: "u-alpha" }, results: [] };
    mockFetch(baseRoutes({ "GET /api/export": { body: data } }));
    const created: Blob[] = [];
    vi.stubGlobal("URL", {
      createObjectURL: vi.fn((b: Blob) => {
        created.push(b);
        return "blob:synthetic-1";
      }),
      revokeObjectURL: vi.fn(),
    });
    let downloadName = "";
    let href = "";
    const click = vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(function (this: HTMLAnchorElement) {
      downloadName = this.download;
      href = this.getAttribute("href") ?? "";
    });
    render(<PatientView onExpired={vi.fn()} />);
    await userEvent.click(await screen.findByRole("button", { name: "Download my data (JSON)" }));
    await waitFor(() => expect(URL.revokeObjectURL).toHaveBeenCalledWith("blob:synthetic-1"));
    expect(click).toHaveBeenCalledTimes(1);
    expect(downloadName).toBe("my-data.json");
    expect(href).toBe("blob:synthetic-1");
    expect(await created[0].text()).toBe(JSON.stringify(data, null, 2));
    click.mockRestore();
    vi.unstubAllGlobals();
  });

  it("PatientView (g) the access log shows a denied row as denied", async () => {
    mockFetch(
      baseRoutes({
        "GET /api/audit/mine": {
          body: [
            audit({ id: "a-2", outcome: "denied", actorRole: "clinician" }),
            audit({ id: "a-1", outcome: "allowed", action: "results.read", actorRole: "patient" }),
          ],
        },
      }),
    );
    render(<PatientView onExpired={vi.fn()} />);
    const heading = await screen.findByRole("heading", { name: "Who looked at my data" });
    const table = within(heading.parentElement as HTMLElement).getByRole("table");
    const rows = within(table).getAllByRole("row");
    expect(rows[1]).toHaveTextContent("denied");
    expect(rows[1]).not.toHaveTextContent("allowed");
    expect(rows[2]).toHaveTextContent("allowed");
    expect(rows[2]).toHaveTextContent("results.read");
  });

  it("PatientView (h) a 401 on load calls onExpired", async () => {
    mockFetch(baseRoutes({ "GET /api/results": { status: 401, body: { error: "Sign in required" } } }));
    const onExpired = vi.fn();
    render(<PatientView onExpired={onExpired} />);
    await waitFor(() => expect(onExpired).toHaveBeenCalled());
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("PatientView (i) another load failure shows an alert", async () => {
    mockFetch(baseRoutes({ "GET /api/results": { status: 502, body: { error: "gateway" } } }));
    const onExpired = vi.fn();
    render(<PatientView onExpired={onExpired} />);
    expect(await screen.findByRole("alert")).toBeInTheDocument();
    expect(onExpired).not.toHaveBeenCalled();
  });

  it("PatientView (j) an empty access log and a failed export are reported", async () => {
    mockFetch(baseRoutes({ "GET /api/export": { status: 502, body: { error: "gateway" } } }));
    render(<PatientView onExpired={vi.fn()} />);
    expect(await screen.findByText("No access recorded yet.")).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Download my data (JSON)" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("Could not export");
  });

  it("PatientView (k) a 401 on export or on the consent refetch calls onExpired", async () => {
    let list: Consent[] = [];
    mockFetch(
      baseRoutes({
        "GET /api/export": { status: 401, body: { error: "Sign in required" } },
        "GET /api/consents": [{ body: list }, { status: 401, body: { error: "Sign in required" } }],
        "POST /api/consents": { status: 201, body: consent() },
      }),
    );
    const onExpired = vi.fn();
    render(<PatientView onExpired={onExpired} />);
    await userEvent.click(await screen.findByRole("button", { name: "Download my data (JSON)" }));
    await waitFor(() => expect(onExpired).toHaveBeenCalledTimes(1));
    await userEvent.click(screen.getByRole("button", { name: "Grant access to Dr. Silva (synthetic)" }));
    await waitFor(() => expect(onExpired).toHaveBeenCalledTimes(2));
    expect(list).toEqual([]);
  });

  it("PatientView (l) a failed consents refetch after a successful grant says the change was saved", async () => {
    mockFetch(
      baseRoutes({
        "GET /api/consents": [{ body: [] }, { status: 502, body: { error: "gateway" } }],
        "POST /api/consents": { status: 201, body: consent() },
      }),
    );
    render(<PatientView onExpired={vi.fn()} />);
    await userEvent.click(await screen.findByRole("button", { name: "Grant access to Dr. Silva (synthetic)" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("Your change was saved, but the list could not refresh");
  });

  it("PatientView (m) a 401 on grant or revoke calls onExpired", async () => {
    mockFetch(baseRoutes({ "POST /api/consents": { status: 401, body: { error: "Sign in required" } } }));
    const onExpired = vi.fn();
    render(<PatientView onExpired={onExpired} />);
    await userEvent.click(await screen.findByRole("button", { name: "Grant access to Dr. Silva (synthetic)" }));
    await waitFor(() => expect(onExpired).toHaveBeenCalledTimes(1));
    expect(screen.queryByRole("alert")).toBeNull();
  });
});
