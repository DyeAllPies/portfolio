import { formatTime } from "../format";
import type { Result } from "../types";

const FLAGS: Record<string, string> = { H: "High", L: "Low" };

function range(r: Result): string {
  if (r.low !== null && r.high !== null) return `${r.low} - ${r.high}`;
  if (r.low !== null) return `>= ${r.low}`;
  if (r.high !== null) return `<= ${r.high}`;
  return "-";
}

export function ResultsTable({ results }: { results: Result[] }) {
  if (results.length === 0) return <p>No results yet.</p>;
  return (
    <table>
      <thead>
        <tr>
          <th>Test</th>
          <th>Value</th>
          <th>Reference range</th>
          <th>Flag</th>
          <th>Status</th>
          <th>Date</th>
        </tr>
      </thead>
      <tbody>
        {results.map((r) => {
          const abnormal = r.flag === "H" || r.flag === "L";
          return (
            <tr key={r.id}>
              <td>{r.test}</td>
              <td>{r.value === null ? "-" : `${r.value} ${r.unit}`.trim()}</td>
              <td>{range(r)}</td>
              <td>
                <span className={abnormal ? "badge abnormal" : "badge normal"} data-flag={r.flag ?? ""}>
                  {(r.flag && FLAGS[r.flag]) || "Normal"}
                </span>
              </td>
              <td>{r.status}</td>
              <td>{formatTime(r.effective)}</td>
            </tr>
          );
        })}
      </tbody>
    </table>
  );
}
