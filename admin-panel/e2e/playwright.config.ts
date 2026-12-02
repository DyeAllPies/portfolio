import { defineConfig, devices } from '@playwright/test'

// The panel container is started outside (docker run -p 127.0.0.1:8000:8000 clinic-panel):
// the tests target the running container, not a dev server.
export default defineConfig({
  testDir: './tests',
  workers: 1,
  fullyParallel: false,
  retries: process.env.CI ? 1 : 0,
  forbidOnly: !!process.env.CI,
  reporter: 'list',
  use: {
    baseURL: process.env.PANEL_URL ?? 'http://127.0.0.1:8000',
    trace: 'retain-on-failure',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
})
