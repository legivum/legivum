import { defineConfig } from "@playwright/test";

// Snap-packaged editors can inject host GTK paths that are incompatible with
// Playwright's bundled WebKit. They are editor process details, not application
// configuration, so keep browser workers isolated from them.
delete process.env.GIO_EXTRA_MODULES;
delete process.env.GIO_MODULE_DIR;
delete process.env.GTK_PATH;
delete process.env.LD_LIBRARY_PATH;

const desktopViewport = { width: 1440, height: 1000 };
const narrowViewport = { width: 390, height: 844 };

export default defineConfig({
  testDir: "./e2e",
  fullyParallel: true,
  forbidOnly: true,
  retries: 0,
  timeout: 30_000,
  expect: {
    timeout: 5_000,
  },
  reporter: [["line"], ["html", { open: "never" }]],
  use: {
    baseURL: "http://127.0.0.1:4173",
    // API fixtures are page-scoped. Keep the service worker out of unrelated
    // journeys so it cannot bypass those mocks; the dedicated offline suite
    // explicitly opts back in and validates the production worker.
    serviceWorkers: "block",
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
    {
      // The address of a home server without encryption. There the browser takes
      // away several functions that it offers on 127.0.0.1.
      name: "chromium-home-network",
      testMatch:
        /(?:library|book|book-intake|book-cover|reading|to-read|invitation|export|home-network)-flows/u,
      use: {
        browserName: "chromium",
        viewport: desktopViewport,
        baseURL: "http://casaos.local:4173",
        launchOptions: {
          args: ["--host-resolver-rules=MAP casaos.local 127.0.0.1"],
        },
      },
    },
  ],
});
