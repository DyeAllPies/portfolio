import Link from 'next/link'

export default function NotFound() {
  return (
    <section>
      <h2>Patient not found</h2>
      <p>
        <Link href="/">Back to patients</Link>
      </p>
    </section>
  )
}
