import { readdir, readFile } from "node:fs/promises";
import path from "node:path";

const webRoot = path.resolve(import.meta.dirname, "../..");
const distributionRoot = path.join(webRoot, "dist");

const [manifestSource, serviceWorker] = await Promise.all([
  readFile(path.join(distributionRoot, "manifest.webmanifest"), "utf8"),
  readFile(path.join(distributionRoot, "sw.js"), "utf8"),
]);
const workboxRuntimeFiles = (await readdir(distributionRoot)).filter((name) =>
  /^workbox-[a-zA-Z0-9_-]+\.js$/u.test(name),
);
const workboxRuntime =
  workboxRuntimeFiles.length === 1
    ? await readFile(
        path.join(distributionRoot, workboxRuntimeFiles[0]),
        "utf8",
      )
    : "";

const manifest = JSON.parse(manifestSource) as unknown;
const failures: string[] = [];

if (workboxRuntimeFiles.length !== 1) {
  failures.push("The production build must contain one Workbox runtime.");
}

if (!isInstallableManifest(manifest)) {
  failures.push("The web manifest does not match the installability contract.");
}

const precacheUrls = [...serviceWorker.matchAll(/\{url:"([^"]+)"/gu)].map(
  (match) => match[1],
);
if (precacheUrls.length === 0) {
  failures.push("The generated service worker has no precache manifest.");
}

const unsafePrecacheUrls = precacheUrls.filter(
  (url) =>
    url !== "index.html" &&
    url !== "manifest.webmanifest" &&
    url !== "pwa-icon.svg" &&
    url !== "favicon.svg" &&
    !url.startsWith("assets/"),
);
if (unsafePrecacheUrls.length > 0) {
  failures.push(
    `The service worker precaches non-shell URLs: ${unsafePrecacheUrls.join(", ")}.`,
  );
}

const requiredDenylistFragments = [
  "api",
  "connect",
  "auth",
  "login",
  "setup",
  "join",
  "health",
  "openapi",
  "mcp",
];
for (const fragment of requiredDenylistFragments) {
  if (!serviceWorker.includes(`^\\/${fragment}`)) {
    failures.push(`The generated navigation denylist is missing /${fragment}.`);
  }
}

const runtimeStrategies = [
  ...serviceWorker.matchAll(
    /\b(CacheFirst|NetworkFirst|NetworkOnly|StaleWhileRevalidate)\b/gu,
  ),
].map((match) => match[1]);
const approvedOcrCache =
  runtimeStrategies.length === 1 &&
  runtimeStrategies[0] === "CacheFirst" &&
  serviceWorker.includes("origin===self.location.origin") &&
  serviceWorker.includes('pathname.startsWith("/ocr/")') &&
  serviceWorker.includes('cacheName:"legivum-ocr-runtime-v1"') &&
  serviceWorker.includes("maxEntries:6") &&
  serviceWorker.includes("maxAgeSeconds:31536e3");
if (runtimeStrategies.length > 0 && !approvedOcrCache) {
  failures.push(
    "The service worker contains an unapproved runtime cache strategy.",
  );
}

if (!serviceWorker.includes("skipWaiting()")) {
  failures.push("The generated service worker does not activate updates.");
}

if (!serviceWorker.includes("clientsClaim()")) {
  failures.push("The generated service worker does not claim open clients.");
}

for (const moduleName of ["core", "precaching", "routing", "strategies"]) {
  if (!workboxRuntime.includes(`workbox:${moduleName}:`)) {
    failures.push(
      `The generated service worker is missing Workbox ${moduleName}.`,
    );
  }
}

if (failures.length > 0) {
  for (const failure of failures) {
    process.stderr.write(`${failure}\n`);
  }
  process.exitCode = 1;
} else {
  process.stdout.write(
    `PWA build contract passed (${precacheUrls.length.toString()} shell/static entries).\n`,
  );
}

function isInstallableManifest(value: unknown): boolean {
  if (!isRecord(value)) {
    return false;
  }

  return (
    value.name === "Legivum" &&
    value.short_name === "Legivum" &&
    value.lang === "en" &&
    value.start_url === "/" &&
    value.scope === "/" &&
    value.display === "standalone" &&
    Array.isArray(value.icons) &&
    value.icons.some(
      (icon) =>
        isRecord(icon) &&
        icon.src === "/pwa-icon.svg" &&
        icon.type === "image/svg+xml" &&
        typeof icon.purpose === "string" &&
        icon.purpose.split(" ").includes("maskable"),
    )
  );
}

function isRecord(value: unknown): value is Readonly<Record<string, unknown>> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}
