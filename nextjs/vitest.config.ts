import { defineConfig } from 'vitest/config'

// Unit tests only: e2e/*.spec.ts belongs to Playwright.
export default defineConfig({
  test: {
    environment: 'node',
    include: ['lib/**/*.test.{ts,tsx}', 'app/**/*.test.{ts,tsx}'],
  },
})
