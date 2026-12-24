import path from "node:path";
import { fileURLToPath } from "node:url";

import { storybookTest } from "@storybook/addon-vitest/vitest-plugin";
import tailwindcss from "@tailwindcss/vite";
import react from "@vitejs/plugin-react";
import { playwright } from "@vitest/browser-playwright";
import { defineConfig } from "vitest/config";

const currentDirectory = path.dirname(fileURLToPath(import.meta.url));

export default defineConfig({
  plugins: [react(), tailwindcss()],
  publicDir: "./src/test/public",
  optimizeDeps: {
    include: [
      "i18next",
      "react",
      "react-dom/client",
      "react-i18next",
      "react-router",
      "tesseract.js",
    ],
  },
  test: {
    passWithNoTests: false,
    retry: 0,
    projects: [
      {
        extends: true,
        test: {
          name: "unit",
          environment: "node",
          include: ["src/**/*.unit.test.ts"],
        },
      },
      {
        extends: true,
        test: {
          name: "browser",
          // Browser files share one MSW service-worker scope and one IndexedDB
          // origin. File-level parallelism lets one file reset handlers or
          // delete a partition while another file is using it.
          fileParallelism: false,
          include: ["src/**/*.browser.test.{ts,tsx}"],
          setupFiles: ["./src/test/browserSetup.ts"],
          browser: {
            enabled: true,
            provider: playwright(),
            headless: true,
            instances: [{ browser: "chromium" }],
            // One recording runs through the whole suite and grows with it: near
            // its end a 4 ms test took 340 ms, the suite twice as long, and slow
            // runners stopped answering. Record a failure when looking into it:
            // vitest run --project browser --browser.trace=retain-on-failure
          },
        },
      },
      {
        extends: true,
        plugins: [
          storybookTest({
            configDir: path.join(currentDirectory, ".storybook"),
          }),
        ],
        test: {
          name: "storybook",
          // Story files run in parallel browser contexts; Playwright's trace
          // writer intermittently races when several finalize at once
          // ("tracing.stopChunk: file data stream has unexpected number of
          // bytes"). Stories are deterministic and locally reproducible, so the
          // failure diagnostic is not worth the flake here.
          browser: {
            enabled: true,
            provider: playwright(),
            headless: true,
            instances: [{ browser: "chromium" }],
          },
        },
      },
    ],
  },
});
