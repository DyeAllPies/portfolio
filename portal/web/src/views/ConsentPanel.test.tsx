import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { calls, clinicians, consent, mockFetch } from "../test/mockFetch";
import { ConsentPanel } from "./ConsentPanel";

describe("ConsentPanel", () => {
  it("ConsentPanel (a) shows the plain-language notice and No access without a consent", () => {
    render(<ConsentPanel clinicians={clinicians} consents={[]} onChanged={vi.fn()} onExpired={vi.fn()} />);
    expect(screen.getByText(/Access is for care only/)).toBeInTheDocument();
    expect(screen.getByText("No access")).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "Past consents" })).toBeNull();
  });

  it("ConsentPanel (c) revoke sends the consent's own id and then calls onChanged", async () => {
    const fetchMock = mockFetch({ "DELETE /api/consents/c-9": { body: consent({ id: "c-9" }) } });
    const onChanged = vi.fn();
    render(<ConsentPanel clinicians={clinicians} consents={[consent({ id: "c-9" })]} onChanged={onChanged} onExpired={vi.fn()} />);
    expect(screen.getByText(/Access granted \(2026-03-02 10:00\)/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Revoke access to Dr. Silva (synthetic)" }));
    await vi.waitFor(() => expect(onChanged).toHaveBeenCalledTimes(1));
    expect(calls(fetchMock)).toEqual(["DELETE /api/consents/c-9"]);
  });

  it("ConsentPanel (e) a failed revoke shows an alert, skips onChanged and re-enables the button", async () => {
    mockFetch({ "DELETE /api/consents/c-9": { status: 404, body: { error: "Consent not found" } } });
    const onChanged = vi.fn();
    render(<ConsentPanel clinicians={clinicians} consents={[consent({ id: "c-9" })]} onChanged={onChanged} onExpired={vi.fn()} />);
    const button = screen.getByRole("button", { name: "Revoke access to Dr. Silva (synthetic)" });
    await userEvent.click(button);
    expect(await screen.findByRole("alert")).toBeInTheDocument();
    expect(onChanged).not.toHaveBeenCalled();
    expect(button).toBeEnabled();
  });

  it("ConsentPanel (f) a past consent for an unknown clinician falls back to the id", () => {
    render(
      <ConsentPanel
        clinicians={clinicians}
        consents={[consent({ clinicianId: "u-gone", revokedAt: "2026-03-05T12:00:00Z" })]}
        onChanged={vi.fn()}
        onExpired={vi.fn()}
      />,
    );
    expect(screen.getByText(/u-gone: revoked 2026-03-05 12:00/)).toBeInTheDocument();
  });

  it("ConsentPanel (g) a 401 on grant or revoke calls onExpired and shows no alert", async () => {
    const unauth = { status: 401, body: { error: "Sign in required" } };
    mockFetch({ "POST /api/consents": unauth });
    const onExpired = vi.fn();
    const first = render(<ConsentPanel clinicians={clinicians} consents={[]} onChanged={vi.fn()} onExpired={onExpired} />);
    await userEvent.click(screen.getByRole("button", { name: "Grant access to Dr. Silva (synthetic)" }));
    await vi.waitFor(() => expect(onExpired).toHaveBeenCalledTimes(1));
    expect(screen.queryByRole("alert")).toBeNull();
    first.unmount();

    mockFetch({ "DELETE /api/consents/c-9": unauth });
    render(<ConsentPanel clinicians={clinicians} consents={[consent({ id: "c-9" })]} onChanged={vi.fn()} onExpired={onExpired} />);
    await userEvent.click(screen.getByRole("button", { name: "Revoke access to Dr. Silva (synthetic)" }));
    await vi.waitFor(() => expect(onExpired).toHaveBeenCalledTimes(2));
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("ConsentPanel (h) a failed refresh after a saved change says the change was saved", async () => {
    mockFetch({ "POST /api/consents": { status: 201, body: consent() } });
    const onChanged = vi.fn().mockRejectedValue(new Error("refresh failed"));
    render(<ConsentPanel clinicians={clinicians} consents={[]} onChanged={onChanged} onExpired={vi.fn()} />);
    const button = screen.getByRole("button", { name: "Grant access to Dr. Silva (synthetic)" });
    await userEvent.click(button);
    expect(await screen.findByRole("alert")).toHaveTextContent("Your change was saved, but the list could not refresh");
    expect(screen.getByRole("alert")).not.toHaveTextContent("Could not update access");
    expect(button).toBeEnabled();
  });
});
