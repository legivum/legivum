import { defineConfig } from "@playwright/test";

const desktopViewport = { width: 1440, height: 1000 };
const narrowViewport = { width: 390, height: 844 };

export default defineConfig({
  testDir: "./e2e",
  fullyParallel: true,
  forbidOnly: true,
  retries: 0,
  timeout: 15_000,
  expect: {
    timeout: 5_000,
  },
  reporter: [["line"], ["html", { open: "never" }]],
  use: {
    baseURL: "http://127.0.0.1:4173",
    screenshot: "only-on-failure",
    trace: "retain-on-failure",
    video: "retain-on-failure",
  },
  webServer: {
    command:
      "corepack pnpm run build && corepack pnpm run preview --host 127.0.0.1 --port 4173 --strictPort",
    url: "http://127.0.0.1:4173",
    reuseExistingServer: false,
    timeout: 120_000,
  },
  projects: [
    {
      name: "chromium-desktop",
      use: { browserName: "chromium", viewport: desktopViewport },
    },
    {
      name: "chromium-narrow",
      use: { browserName: "chromium", viewport: narrowViewport },
    },
    {
      name: "firefox-desktop",
      use: { browserName: "firefox", viewport: desktopViewport },
    },
    {
      name: "firefox-narrow",
      use: { browserName: "firefox", viewport: narrowViewport },
    },
    {
      name: "webkit-desktop",
      use: { browserName: "webkit", viewport: desktopViewport },
    },
    {
      name: "webkit-narrow",
      use: { browserName: "webkit", viewport: narrowViewport },
    },
  ],
});
