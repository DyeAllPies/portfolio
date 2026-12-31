import Link from 'next/link'
import { notFound } from 'next/navigation'
import { getPatient, listResults } from '../../../lib/fhir'

export const dynamic = 'force-dynamic'

export default async function PatientResults({ params }: { params: Promise<{ id: string }> }) {
  const { id } = await params
  const [patient, results] = await Promise.all([getPatient(id), listResults(id)])
  if (patient === null) notFound()
  return (
    <section>
      <p>
        <Link href="/">Back to patients</Link>
      </p>
      <h2>
        {patient.given} {patient.family}
      </h2>
      <p className="muted">
        MRN {patient.mrn} · born {patient.birthDate} · {patient.gender}
      </p>
      {results.length === 0 ? (
        <p>No results for this patient.</p>
      ) : (
        <table>
          <thead>
            <tr>
              <th>Test</th>
              <th>Code</th>
              <th>Result</th>
              <th>Reference</th>
              <th>Flag</th>
              <th>Status</th>
              <th>Time</th>
            </tr>
          </thead>
          <tbody>
            {results.map((r) => (
              <tr key={r.id} data-testid="result-row" className={r.abnormal ? 'abnormal' : undefined}>
                <td>{r.display}</td>
                <td className="muted">{r.code}</td>
                <td>
                  {r.value} {r.unit}
                </td>
                <td className="muted">{r.range}</td>
                <td>
                  {r.abnormal && (
                    <span data-testid="flag" className="badge">
                      {r.flag} abnormal
                    </span>
                  )}
                </td>
                <td>{r.status}</td>
                <td className="muted">{r.effective}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <p>Total: {results.length}</p>
    </section>
  )
}
