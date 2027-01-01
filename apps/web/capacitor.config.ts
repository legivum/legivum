import type { CapacitorConfig } from "@capacitor/cli";

const config: CapacitorConfig = {
  appId: "io.github.legivum.mobile",
  appName: "Legivum",
  webDir: "dist",
  loggingBehavior: "none",
  server: {
    androidScheme: "https",
    hostname: "localhost",
    // What the app shows instead of itself on an older web view than below.
    errorPath: "update-webview.html",
  },
  android: {
    // The styles use cascade layers and color-mix(), which version 111 has.
    minWebViewVersion: 111,
    allowMixedContent: false,
  },
};

export default config;
