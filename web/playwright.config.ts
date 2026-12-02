import { defineConfig, devices } from '@playwright/test'

// The composed stack is started outside (docker compose up -d --build gateway web):
// the test targets the stack, not a dev server.
export default defineConfig({
  testDir: './e2e',
  retries: process.env.CI ? 1 : 0,
  forbidOnly: !!process.env.CI,
  reporter: 'list',
  use: { baseURL: process.env.WEB_URL ?? 'http://localhost:8081' },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
})
