import type { Metadata } from 'next'
import type { ReactNode } from 'react'
import './globals.css'

export const metadata: Metadata = { title: 'Lab results' }

export default function RootLayout({ children }: { children: ReactNode }) {
  return (
    <html lang="en">
      <body>
        <main>
          <h1>Lab results</h1>
          <p className="note">Synthetic data only.</p>
          {children}
        </main>
      </body>
    </html>
  )
}
