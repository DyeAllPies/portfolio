import { render, screen, waitFor } from "@testing-library/react";
import { audit, mockFetch } from "../test/mockFetch";
import { AdminView } from "./AdminView";

describe("AdminView", () => {
  it("AdminView (a) renders audit rows in the order given", async () => {
    mockFetch({
      "GET /api/audit": {
        body: [
          audit({ id: "a-2", at: "2026-03-04T10:00:00Z", action: "audit.read", patientId: null, detail: "why" }),
          audit({ id: "a-1", outcome: "denied" }),
        ],
      },
    });
    render(<AdminView onExpired={vi.fn()} />);
    expect(screen.getByRole("heading", { name: "Audit log" })).toBeInTheDocument();
    const rows = await screen.findAllByRole("row");
    expect(rows).toHaveLength(3);
    expect(rows[1]).toHaveTextContent("2026-03-04 10:00");
    expect(rows[1]).toHaveTextContent("audit.read");
    expect(rows[1]).toHaveTextContent("why");
    expect(rows[2]).toHaveTextContent("denied");
    expect(rows[2]).toHaveTextContent("p-alpha");
  });

  it("AdminView (b) an empty log shows the empty message", async () => {
    mockFetch({ "GET /api/audit": { body: [] } });
    render(<AdminView onExpired={vi.fn()} />);
    expect(await screen.findByText("No audit entries.")).toBeInTheDocument();
    expect(screen.queryByRole("table")).toBeNull();
  });

  it("AdminView (c) a failure shows an alert", async () => {
    mockFetch({ "GET /api/audit": { status: 403, body: { error: "Forbidden" } } });
    render(<AdminView onExpired={vi.fn()} />);
    expect(await screen.findByRole("alert")).toBeInTheDocument();
  });

  it("AdminView (d) a 401 calls onExpired", async () => {
    mockFetch({ "GET /api/audit": { status: 401, body: { error: "Sign in required" } } });
    const onExpired = vi.fn();
    render(<AdminView onExpired={onExpired} />);
    await waitFor(() => expect(onExpired).toHaveBeenCalled());
    expect(screen.queryByRole("alert")).toBeNull();
  });
});
