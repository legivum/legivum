import { readdir, readFile } from "node:fs/promises";
import path from "node:path";
import { pathToFileURL } from "node:url";
import { gzipSync } from "node:zlib";

const KIBIBYTE = 1024;
const MEBIBYTE = 1024 * 1024;

// The startup budgets bound the initial, always-shipped application payload and
// must not be relaxed for the on-device OCR engine. The M3 ZXing camera decoder
// is a lazy chunk that is still counted here, while the per-asset ceiling keeps
// any single dependency from being folded into one monolith.
export const CSS_TOTAL_BUDGET_KIB = 30;
// Durable library sync uses one lazy runtime boundary. Its measured total
// was 341.1 KiB under a 342 KiB envelope. The shared UI system (accessible
// menus, dialogs, toasts, the shelf view, theme choice and the signed-in home)
// measures 343.5 KiB after removing the components and strings it replaced.
// The password reset screen adds 1.0 KiB (344.5 KiB measured). Android back
// handling, reading-to-book links and filter-only search browsing bring it to
// 345.0 KiB. Generated cover designs (four layouts, sixteen colours, the
// picker) and the on-device photo cropper measure 347.9 KiB; covers on
// reading rows and the native service-worker cleanup bring it to 348.0 KiB,
// and the react-router 8.5.2 security patch to 349.9 KiB. Offline launches,
// sign-out without a connection and deleting local data (session records, the
// cross-tab lock, the partition lifecycle and their texts in two languages)
// measure 357.6 KiB. Shipping only the striped formats of the barcode library
// and adding the photo corner editor brings it down to 275.8 KiB. Everything up to
// release 0.3.0 (import, export, assistants, goals, notes) fits below 358 KiB.
// Sharing a quote as a picture measures 363.9 KiB; 6.5 KiB of that is a chunk
// which is fetched only when somebody shares, but it is counted here like every
// lazy chunk. Categories under each other bring it to 366.1 KiB, and undoing an
// import to 368.8 KiB: 1.8 KiB in the chunk of the import page and 1.0 KiB of texts
// in each language, of which a reader fetches one; nothing of it is in the entry.
// The app on a phone without a server has a budget of its own; with what everybody
// gets of it (its texts, the reminder, menus for web views without popovers) the
// total measures 375.1 KiB. Answering from the phone when the server does not, and
// sending changes later, brings it to 390.3 KiB: 13 KiB of rules and the queue, in
// chunks that are fetched after the first screen, and the words for it. Notes,
// ratings, goals and the list of books to read in the same way measure 398.4 KiB:
// 2 KiB of it moved here from the phone-only chunks, as both ways now use it, and
// the largest asset stays at 93.7 KiB. Looking a book up without a server (its
// question, switch and words; the rules are in a phone-only chunk) and the words for
// moving a phone's books to a server, each in two languages, bring the total to
// 404.8 KiB. Knowing whether the server answers, the sign for it, the sync window and
// pages that say they need a connection bring it to 407.6 KiB, half of that words in two
// languages. Allow a bounded 1 KiB increase in total while preserving the per-asset and
// native-only gates below.
export const STARTUP_JS_TOTAL_BUDGET_KIB = 409;
export const STARTUP_JS_LARGEST_BUDGET_KIB = 170;
export const NATIVE_AUTH_GZIP_BUDGET_KIB = 16;
export const NATIVE_BARCODE_GZIP_BUDGET_KIB = 16;
// Signing in from the Android app, and the books it keeps without a server: the
// answers of the API on the phone, the backup file, looking a book up, moving to a
// server, and the pages.
export const PHONE_ONLY_GZIP_BUDGET_KIB = 36;

// The Tesseract runtime is downloaded on demand and self-hosted from the same
// origin. Its combined raw footprint (lazy engine chunk plus the copied worker,
// language models and LSTM cores) is bounded separately from the startup gate.
export const OCR_RAW_TOTAL_BUDGET_MIB = 45;

// Deterministic name produced by the `ocr-engine` manual chunk in vite.config.
// Only this exact shape earns the startup-budget exemption, so an arbitrarily
// named heavy chunk cannot masquerade as the OCR engine.
export const OCR_ENGINE_CHUNK_PATTERN =
  /^assets\/ocr-engine-[A-Za-z0-9_-]+\.js$/u;
export const NATIVE_AUTH_CHUNK_PATTERN =
  /^assets\/native-auth-[A-Za-z0-9_-]+\.js$/u;
export const NATIVE_BARCODE_CHUNK_PATTERN =
  /^assets\/native-barcode-[A-Za-z0-9_-]+\.js$/u;

// The lazy chunks that only the Android app asks for. They hold what nothing else
// uses; a manual chunk would take shared code with it.
export const PHONE_ONLY_CHUNK_PATTERN =
  /^assets\/(?:PhoneAuthProvider|PhoneNotices|RestoreBackup|bookLookup|phoneRoutes|nativeLocalStore|mover|moveComparison)-[A-Za-z0-9_-]+\.js$/u;

// The same-origin OCR runtime the worker requires at recognition time. Missing
// any of these means the production image cannot run OCR without a third party.
export const REQUIRED_OCR_RUNTIME_FILES = Object.freeze([
  "ocr/worker.min.js",
  "ocr/lang/tur.traineddata.gz",
  "ocr/lang/eng.traineddata.gz",
  "ocr/core/tesseract-core-lstm.wasm.js",
  "ocr/core/tesseract-core-simd-lstm.wasm.js",
  "ocr/core/tesseract-core-relaxedsimd-lstm.wasm.js",
]);

export function classifyAsset(relativePath) {
  const normalized = relativePath.split(path.sep).join("/");
  if (normalized === "ocr" || normalized.startsWith("ocr/")) {
    return "ocr-runtime";
  }
  if (OCR_ENGINE_CHUNK_PATTERN.test(normalized)) {
    return "ocr-engine";
  }
  if (NATIVE_AUTH_CHUNK_PATTERN.test(normalized)) {
    return "native-auth";
  }
  if (NATIVE_BARCODE_CHUNK_PATTERN.test(normalized)) {
    return "native-barcode";
  }
  if (PHONE_ONLY_CHUNK_PATTERN.test(normalized)) {
    return "phone-only";
  }
  const extension = path.extname(normalized);
  if (extension === ".js") {
    return "startup-js";
  }
  if (extension === ".css") {
    return "startup-css";
  }
  return "other";
}

export function parseInitialEntryFiles(indexHtml) {
  const files = new Set();
  const patterns = [
    /<script[^>]*\bsrc="([^"]+)"/gu,
    /<link[^>]*\brel="modulepreload"[^>]*\bhref="([^"]+)"/gu,
  ];
  for (const pattern of patterns) {
    for (const match of indexHtml.matchAll(pattern)) {
      files.add(match[1].replace(/^\//u, ""));
    }
  }
  return files;
}

function sumBytes(assets, selector) {
  return assets.reduce((total, asset) => total + selector(asset), 0);
}

export function evaluateBundle(assets, initialEntryFiles) {
  const entrySet = new Set(initialEntryFiles);
  const groups = {
    "startup-js": [],
    "startup-css": [],
    "ocr-engine": [],
    "native-auth": [],
    "native-barcode": [],
    "phone-only": [],
    "ocr-runtime": [],
    other: [],
  };
  for (const asset of assets) {
    groups[classifyAsset(asset.relativePath)].push(asset);
  }

  const failures = [];
  const report = [];

  const cssAssets = groups["startup-css"];
  if (cssAssets.length === 0) {
    failures.push("No CSS production asset was generated.");
  } else {
    const cssKib = sumBytes(cssAssets, (asset) => asset.gzipBytes) / KIBIBYTE;
    report.push(
      `CSS gzip total: ${cssKib.toFixed(1)} KiB / ${CSS_TOTAL_BUDGET_KIB} KiB`,
    );
    if (cssKib > CSS_TOTAL_BUDGET_KIB) {
      failures.push(
        `CSS assets exceed the gzip budget by ${(cssKib - CSS_TOTAL_BUDGET_KIB).toFixed(1)} KiB.`,
      );
    }
  }

  const startupJs = groups["startup-js"];
  if (startupJs.length === 0) {
    failures.push("No startup JavaScript production asset was generated.");
  } else {
    const totalKib = sumBytes(startupJs, (asset) => asset.gzipBytes) / KIBIBYTE;
    report.push(
      `Startup JavaScript gzip total: ${totalKib.toFixed(1)} KiB / ${STARTUP_JS_TOTAL_BUDGET_KIB} KiB`,
    );
    if (totalKib > STARTUP_JS_TOTAL_BUDGET_KIB) {
      failures.push(
        `Startup JavaScript assets exceed the gzip budget by ${(totalKib - STARTUP_JS_TOTAL_BUDGET_KIB).toFixed(1)} KiB.`,
      );
    }

    const largestKib =
      Math.max(...startupJs.map((asset) => asset.gzipBytes)) / KIBIBYTE;
    report.push(
      `Startup JavaScript gzip largest asset: ${largestKib.toFixed(1)} KiB / ${STARTUP_JS_LARGEST_BUDGET_KIB} KiB`,
    );
    if (largestKib > STARTUP_JS_LARGEST_BUDGET_KIB) {
      failures.push(
        `Startup JavaScript largest asset exceeds the gzip budget by ${(largestKib - STARTUP_JS_LARGEST_BUDGET_KIB).toFixed(1)} KiB.`,
      );
    }
  }

  const ocrEngineChunks = groups["ocr-engine"];
  if (ocrEngineChunks.length === 0) {
    failures.push(
      "The deterministic OCR engine chunk (assets/ocr-engine-*.js) is missing; the Tesseract runtime may have been merged into the startup bundle.",
    );
  }
  const eagerOcrChunks = ocrEngineChunks.filter((asset) =>
    entrySet.has(asset.relativePath),
  );
  if (eagerOcrChunks.length > 0) {
    failures.push(
      `The OCR engine chunk is eagerly loaded from the initial entry (${eagerOcrChunks
        .map((asset) => asset.relativePath)
        .join(", ")}); it must stay behind a dynamic import.`,
    );
  }

  const nativeAuthChunks = groups["native-auth"];
  if (nativeAuthChunks.length === 0) {
    failures.push("The deterministic native auth chunk is missing.");
  } else {
    const nativeAuthKib =
      sumBytes(nativeAuthChunks, (asset) => asset.gzipBytes) / KIBIBYTE;
    report.push(
      `Native auth gzip total: ${nativeAuthKib.toFixed(1)} KiB / ${NATIVE_AUTH_GZIP_BUDGET_KIB} KiB`,
    );
    if (nativeAuthKib > NATIVE_AUTH_GZIP_BUDGET_KIB) {
      failures.push(
        `Native auth assets exceed the gzip budget by ${(nativeAuthKib - NATIVE_AUTH_GZIP_BUDGET_KIB).toFixed(1)} KiB.`,
      );
    }
  }
  const eagerNativeAuthChunks = nativeAuthChunks.filter((asset) =>
    entrySet.has(asset.relativePath),
  );
  if (eagerNativeAuthChunks.length > 0) {
    failures.push(
      "The native auth chunk must not be eagerly loaded by the web entry.",
    );
  }

  const nativeBarcodeChunks = groups["native-barcode"];
  if (nativeBarcodeChunks.length === 0) {
    failures.push("The deterministic native barcode chunk is missing.");
  } else {
    const nativeBarcodeKib =
      sumBytes(nativeBarcodeChunks, (asset) => asset.gzipBytes) / KIBIBYTE;
    report.push(
      `Native barcode gzip total: ${nativeBarcodeKib.toFixed(1)} KiB / ${NATIVE_BARCODE_GZIP_BUDGET_KIB} KiB`,
    );
    if (nativeBarcodeKib > NATIVE_BARCODE_GZIP_BUDGET_KIB) {
      failures.push(
        `Native barcode assets exceed the gzip budget by ${(nativeBarcodeKib - NATIVE_BARCODE_GZIP_BUDGET_KIB).toFixed(1)} KiB.`,
      );
    }
  }
  const eagerNativeBarcodeChunks = nativeBarcodeChunks.filter((asset) =>
    entrySet.has(asset.relativePath),
  );
  if (eagerNativeBarcodeChunks.length > 0) {
    failures.push(
      "The native barcode chunk must not be eagerly loaded by the web entry.",
    );
  }

  const phoneOnlyChunks = groups["phone-only"];
  if (phoneOnlyChunks.length === 0) {
    failures.push("The phone-only chunks are missing.");
  } else {
    const phoneOnlyKib =
      sumBytes(phoneOnlyChunks, (asset) => asset.gzipBytes) / KIBIBYTE;
    report.push(
      `Phone-only gzip total: ${phoneOnlyKib.toFixed(1)} KiB / ${PHONE_ONLY_GZIP_BUDGET_KIB} KiB`,
    );
    if (phoneOnlyKib > PHONE_ONLY_GZIP_BUDGET_KIB) {
      failures.push(
        `Phone-only assets exceed the gzip budget by ${(phoneOnlyKib - PHONE_ONLY_GZIP_BUDGET_KIB).toFixed(1)} KiB.`,
      );
    }
  }
  if (phoneOnlyChunks.some((asset) => entrySet.has(asset.relativePath))) {
    failures.push(
      "The phone-only chunk must not be eagerly loaded by the web entry.",
    );
  }

  const ocrRuntime = groups["ocr-runtime"];
  const ocrRuntimePaths = new Set(
    ocrRuntime.map((asset) => asset.relativePath.split(path.sep).join("/")),
  );
  for (const required of REQUIRED_OCR_RUNTIME_FILES) {
    if (!ocrRuntimePaths.has(required)) {
      failures.push(`Missing required OCR runtime asset: ${required}.`);
    }
  }

  const ocrRawBytes = sumBytes(
    [...ocrEngineChunks, ...ocrRuntime],
    (asset) => asset.rawBytes,
  );
  const ocrRawMib = ocrRawBytes / MEBIBYTE;
  report.push(
    `OCR runtime raw total: ${ocrRawMib.toFixed(1)} MiB / ${OCR_RAW_TOTAL_BUDGET_MIB} MiB`,
  );
  if (ocrRawBytes > OCR_RAW_TOTAL_BUDGET_MIB * MEBIBYTE) {
    failures.push(
      `OCR runtime assets exceed the raw budget by ${(ocrRawMib - OCR_RAW_TOTAL_BUDGET_MIB).toFixed(1)} MiB.`,
    );
  }

  return { failures, report };
}

async function findFiles(directory) {
  const entries = await readdir(directory, { withFileTypes: true });
  const nestedFiles = await Promise.all(
    entries.map((entry) => {
      const entryPath = path.join(directory, entry.name);
      return entry.isDirectory() ? findFiles(entryPath) : [entryPath];
    }),
  );

  return nestedFiles.flat();
}

async function readAssets(distributionDirectory) {
  const files = await findFiles(distributionDirectory);
  return Promise.all(
    files.map(async (file) => {
      const contents = await readFile(file);
      return {
        relativePath: path
          .relative(distributionDirectory, file)
          .split(path.sep)
          .join("/"),
        rawBytes: contents.length,
        gzipBytes: gzipSync(contents).length,
      };
    }),
  );
}

async function main() {
  const repositoryRoot = path.resolve(import.meta.dirname, "..");
  const distributionDirectory = path.join(
    repositoryRoot,
    "apps",
    "web",
    "dist",
  );
  const assets = await readAssets(distributionDirectory);
  const indexHtml = await readFile(
    path.join(distributionDirectory, "index.html"),
    "utf8",
  );
  const { failures, report } = evaluateBundle(
    assets,
    parseInitialEntryFiles(indexHtml),
  );

  for (const line of report) {
    process.stdout.write(`${line}\n`);
  }
  if (failures.length > 0) {
    for (const failure of failures) {
      process.stderr.write(`${failure}\n`);
    }
    process.exitCode = 1;
  }
}

if (import.meta.url === pathToFileURL(process.argv[1]).href) {
  await main();
}
