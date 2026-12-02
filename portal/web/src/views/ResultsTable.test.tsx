import { render, screen, within } from "@testing-library/react";
import { results } from "../test/mockFetch";
import { ResultsTable } from "./ResultsTable";

describe("ResultsTable", () => {
  it("ResultsTable (a) renders units, ranges and the flag badges", () => {
    render(<ResultsTable results={results} />);
    const rows = screen.getAllByRole("row");
    expect(within(rows[1]).getByText("5.9 mmol/L")).toBeInTheDocument();
    expect(within(rows[1]).getByText("3.5 - 5.1")).toBeInTheDocument();
    expect(within(rows[1]).getByText("High")).toHaveAttribute("data-flag", "H");
    expect(within(rows[1]).getByText("High")).toHaveClass("abnormal");
    expect(within(rows[2]).getByText("Low")).toHaveAttribute("data-flag", "L");
    expect(within(rows[3]).getByText("Normal")).toHaveAttribute("data-flag", "N");
    expect(within(rows[3]).getByText("Normal")).not.toHaveClass("abnormal");
    expect(within(rows[1]).getByText("2026-03-01 08:30")).toBeInTheDocument();
  });

  it("ResultsTable (b) a null value and a null range render a dash, a null flag is Normal", () => {
    render(<ResultsTable results={[{ ...results[0], id: "r-9", value: null, low: null, high: null, flag: null }]} />);
    const row = screen.getAllByRole("row")[1];
    expect(within(row).getAllByText("-")).toHaveLength(2);
    expect(within(row).getByText("Normal")).toBeInTheDocument();
  });

  it("ResultsTable (c) a single bound renders as a comparison", () => {
    render(
      <ResultsTable
        results={[
          { ...results[0], id: "r-8", low: 3, high: null },
          { ...results[0], id: "r-7", low: null, high: 5 },
        ]}
      />,
    );
    expect(screen.getByText(">= 3")).toBeInTheDocument();
    expect(screen.getByText("<= 5")).toBeInTheDocument();
  });

  it("ResultsTable (d) an empty list shows the empty message", () => {
    render(<ResultsTable results={[]} />);
    expect(screen.getByText("No results yet.")).toBeInTheDocument();
    expect(screen.queryByRole("table")).toBeNull();
  });
});
