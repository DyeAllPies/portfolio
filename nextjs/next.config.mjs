import { dirname } from 'node:path'
import { fileURLToPath } from 'node:url'

// The app is its own root, so server.js lands at the top of .next/standalone
// whatever lockfiles sit above this directory.
const root = dirname(fileURLToPath(import.meta.url))

/** @type {import('next').NextConfig} */
export default {
  output: 'standalone',
  outputFileTracingRoot: root,
  turbopack: { root },
}
