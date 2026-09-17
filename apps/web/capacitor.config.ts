import type { CapacitorConfig } from "@capacitor/cli";

const config: CapacitorConfig = {
  appId: "io.github.legivum.mobile",
  appName: "Legivum",
  webDir: "dist",
  loggingBehavior: "none",
  server: {
    androidScheme: "https",
    hostname: "localhost",
  },
  android: {
    allowMixedContent: false,
  },
};

export default config;
