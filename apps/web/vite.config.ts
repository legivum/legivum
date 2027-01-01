import tailwindcss from "@tailwindcss/vite";
import react from "@vitejs/plugin-react";
import { defineConfig } from "vite";
import { VitePWA } from "vite-plugin-pwa";

import { PWA_NAVIGATION_FALLBACK_DENYLIST } from "./src/app/pwa/pwaCachePolicy";

export default defineConfig({
  optimizeDeps: {
    include: ["dexie"],
  },
  // Only for the journeys that open the app as a home server does.
  preview: { allowedHosts: ["casaos.local"] },
  build: {
    modulePreload: {
      resolveDependencies: (_filename, dependencies) =>
        dependencies.filter(
          (dependency) =>
            !/\/(?:native-auth|native-barcode|PhoneAuthProvider)-/u.test(
              dependency,
            ),
        ),
    },
    rollupOptions: {
      treeshake: {
        // The barcode library does not say that its modules only define
        // things, so unused formats would be shipped with the one in use.
        moduleSideEffects: (id) => !id.includes("/node_modules/@zxing/"),
      },
      output: {
        // Keep the Tesseract dependency tree and its lazy loader in a single,
        // deterministically named chunk so the bundle budget check can account
        // for the on-device OCR engine separately from the initial payload.
        // The chunk is only reachable through a dynamic import, so it stays out
        // of the startup bundle.
        manualChunks(id: string) {
          if (id.includes("/node_modules/@capacitor-mlkit/barcode-scanning/")) {
            return "native-barcode";
          }
          if (
            id.includes("/node_modules/@capacitor/core/") ||
            id.includes("/modules/identity-access/native/nativeAuthBridge")
          ) {
            return "native-auth";
          }
          if (
            id.includes("/node_modules/tesseract.js/") ||
            id.includes("/node_modules/tesseract.js-core/") ||
            id.includes("/modules/intake/ocr/tesseractRuntime")
          ) {
            return "ocr-engine";
          }
          return undefined;
        },
      },
    },
  },
  plugins: [
    react(),
    tailwindcss(),
    VitePWA({
      injectRegister: false,
      registerType: "autoUpdate",
      manifest: {
        name: "Legivum",
        short_name: "Legivum",
        description: "A calm, self-hosted home for your books and reading.",
        lang: "en",
        start_url: "/",
        scope: "/",
        display: "standalone",
        background_color: "#f7f2e8",
        theme_color: "#3f5142",
        icons: [
          {
            src: "/pwa-icon.svg",
            sizes: "any",
            type: "image/svg+xml",
            purpose: "any maskable",
          },
        ],
      },
      workbox: {
        cleanupOutdatedCaches: true,
        clientsClaim: true,
        globPatterns: ["**/*.{css,html,js,svg,woff2}"],
        // All but the first are only for the Android app, which has no service
        // worker.
        globIgnores: [
          "ocr/**",
          "update-webview.html",
          "assets/PhoneAuthProvider-*.js",
          "assets/RestoreBackup-*.js",
          "assets/phoneRoutes-*.js",
          "assets/nativeLocalStore-*.js",
        ],
        navigateFallback: "/index.html",
        navigateFallbackDenylist: [...PWA_NAVIGATION_FALLBACK_DENYLIST],
        runtimeCaching: [
          {
            urlPattern: ({ url }) =>
              url.origin === self.location.origin &&
              url.pathname.startsWith("/ocr/"),
            handler: "CacheFirst",
            options: {
              cacheName: "legivum-ocr-runtime-v1",
              expiration: {
                maxEntries: 6,
                maxAgeSeconds: 60 * 60 * 24 * 365,
              },
            },
          },
        ],
        skipWaiting: true,
      },
    }),
  ],
});
