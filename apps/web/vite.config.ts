import tailwindcss from "@tailwindcss/vite";
import react from "@vitejs/plugin-react";
import { defineConfig } from "vite";
import { VitePWA } from "vite-plugin-pwa";

import { PWA_NAVIGATION_FALLBACK_DENYLIST } from "./src/app/pwa/pwaCachePolicy";

export default defineConfig({
  optimizeDeps: {
    include: ["dexie"],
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
        navigateFallback: "/index.html",
        navigateFallbackDenylist: [...PWA_NAVIGATION_FALLBACK_DENYLIST],
        runtimeCaching: [],
        skipWaiting: true,
      },
    }),
  ],
});
