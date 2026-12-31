import Link from 'next/link'
import { listPatients } from '../lib/fhir'

export const dynamic = 'force-dynamic'

export default async function PatientList() {
  const patients = await listPatients()
  return (
    <section>
      <h2>Patients</h2>
      {patients.length === 0 ? (
        <p>No patients found.</p>
      ) : (
        <table>
          <thead>
            <tr>
              <th>Family</th>
              <th>Given</th>
              <th>MRN</th>
              <th>Born</th>
              <th>Gender</th>
              <th></th>
            </tr>
          </thead>
          <tbody>
            {patients.map((p) => (
              <tr key={p.id} data-testid="patient-row">
                <td>{p.family}</td>
                <td>{p.given}</td>
                <td>{p.mrn}</td>
                <td>{p.birthDate}</td>
                <td>{p.gender}</td>
                <td>
                  <Link href={`/patients/${encodeURIComponent(p.id)}`}>Results</Link>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <p>Total: {patients.length}</p>
    </section>
  )
}
