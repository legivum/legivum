import assert from "node:assert/strict";
import test from "node:test";

import {
  CSS_TOTAL_BUDGET_KIB,
  OCR_ENGINE_CHUNK_PATTERN,
  NATIVE_AUTH_CHUNK_PATTERN,
  NATIVE_AUTH_GZIP_BUDGET_KIB,
  PHONE_ONLY_GZIP_BUDGET_KIB,
  NATIVE_BARCODE_CHUNK_PATTERN,
  NATIVE_BARCODE_GZIP_BUDGET_KIB,
  OCR_RAW_TOTAL_BUDGET_MIB,
  REQUIRED_OCR_RUNTIME_FILES,
  STARTUP_JS_LARGEST_BUDGET_KIB,
  STARTUP_JS_TOTAL_BUDGET_KIB,
  classifyAsset,
  evaluateBundle,
  parseInitialEntryFiles,
} from "../check-web-bundle.mjs";

const KIB = 1024;
const MIB = 1024 * 1024;

function gzip(kib) {
  return Math.round(kib * KIB);
}

function raw(mib) {
  return Math.round(mib * MIB);
}

/**
 * Builds an asset set that mirrors a valid production build: a bounded startup
 * payload, a single lazy OCR engine chunk and the full same-origin OCR runtime.
 */
function validProductionAssets(overrides = []) {
  const assets = [
    { relativePath: "index.html", rawBytes: 740, gzipBytes: 410 },
    {
      relativePath: "assets/index-CPWJcg_h.js",
      rawBytes: raw(0.6),
      gzipBytes: gzip(167.5),
    },
    {
      relativePath: "assets/esm-ZcgBsFGn.js",
      rawBytes: raw(0.47),
      gzipBytes: gzip(125.3),
    },
    {
      relativePath: "assets/dexieLocalDataStore-BNWquFlX.js",
      rawBytes: raw(0.11),
      gzipBytes: gzip(35.5),
    },
    {
      relativePath: "assets/route-AYHVHwXu.js",
      rawBytes: 950,
      gzipBytes: gzip(0.5),
    },
    {
      relativePath: "assets/rolldown-runtime-DAXXjFlN.js",
      rawBytes: 1260,
      gzipBytes: gzip(0.7),
    },
    {
      relativePath: "assets/index-COsKMUd1.css",
      rawBytes: 34240,
      gzipBytes: gzip(7.2),
    },
    {
      relativePath: "assets/ocr-engine-CfwjXjA4.js",
      rawBytes: raw(0.017),
      gzipBytes: gzip(7.4),
    },
    {
      relativePath: "assets/native-auth-Ab12Cd34.js",
      rawBytes: 12000,
      gzipBytes: gzip(5),
    },
    {
      relativePath: "assets/native-barcode-Ef56Gh78.js",
      rawBytes: 14000,
      gzipBytes: gzip(6),
    },
    {
      relativePath: "assets/PhoneAuthProvider-Ij90Kl12.js",
      rawBytes: 60000,
      gzipBytes: gzip(16),
    },
    { relativePath: "ocr/worker.min.js", rawBytes: 111307, gzipBytes: 40000 },
    {
      relativePath: "ocr/lang/tur.traineddata.gz",
      rawBytes: 2141291,
      gzipBytes: 2141291,
    },
    {
      relativePath: "ocr/lang/eng.traineddata.gz",
      rawBytes: 2952873,
      gzipBytes: 2952873,
    },
    {
      relativePath: "ocr/core/tesseract-core-lstm.wasm.js",
      rawBytes: 3896484,
      gzipBytes: 1300000,
    },
    {
      relativePath: "ocr/core/tesseract-core-simd-lstm.wasm.js",
      rawBytes: 3899472,
      gzipBytes: 1300000,
    },
    {
      relativePath: "ocr/core/tesseract-core-relaxedsimd-lstm.wasm.js",
      rawBytes: 3905767,
      gzipBytes: 1300000,
    },
  ];
  return applyOverrides(assets, overrides);
}

function applyOverrides(assets, overrides) {
  let next = assets;
  for (const override of overrides) {
    if (override.remove) {
      next = next.filter((asset) => asset.relativePath !== override.remove);
    } else {
      next = [...next, override];
    }
  }
  return next;
}

function expectFailure(assets, entryFiles, pattern) {
  const { failures } = evaluateBundle(assets, entryFiles);
  assert.ok(
    failures.some((failure) => pattern.test(failure)),
    `expected failure ${pattern}, got: ${failures.join(" | ")}`,
  );
}

const validEntry = parseInitialEntryFiles(
  [
    '<script type="module" crossorigin src="/assets/index-CPWJcg_h.js"></script>',
    '<link rel="modulepreload" crossorigin href="/assets/rolldown-runtime-DAXXjFlN.js">',
    '<link rel="stylesheet" crossorigin href="/assets/index-COsKMUd1.css">',
  ].join("\n"),
);

test("classifyAsset separates OCR runtime, OCR engine, and startup assets", () => {
  assert.equal(classifyAsset("ocr/worker.min.js"), "ocr-runtime");
  assert.equal(
    classifyAsset("ocr/core/tesseract-core-lstm.wasm.js"),
    "ocr-runtime",
  );
  assert.equal(classifyAsset("assets/ocr-engine-CfwjXjA4.js"), "ocr-engine");
  assert.equal(classifyAsset("assets/native-auth-Ab12Cd34.js"), "native-auth");
  assert.equal(
    classifyAsset("assets/native-barcode-Ef56Gh78.js"),
    "native-barcode",
  );
  assert.equal(classifyAsset("assets/index-CPWJcg_h.js"), "startup-js");
  assert.equal(classifyAsset("assets/index-COsKMUd1.css"), "startup-css");
  assert.equal(classifyAsset("index.html"), "other");
});

test("native auth stays lazy and within its isolated budget", () => {
  assert.ok(NATIVE_AUTH_CHUNK_PATTERN.test("assets/native-auth-Ab12Cd34.js"));
  const oversized = validProductionAssets([
    { remove: "assets/native-auth-Ab12Cd34.js" },
    {
      relativePath: "assets/native-auth-Zz99.js",
      rawBytes: raw(0.1),
      gzipBytes: gzip(NATIVE_AUTH_GZIP_BUDGET_KIB + 1),
    },
  ]);
  expectFailure(oversized, validEntry, /native auth assets exceed/iu);
  expectFailure(
    validProductionAssets(),
    new Set([...validEntry, "assets/native-auth-Ab12Cd34.js"]),
    /must not be eagerly loaded/iu,
  );
});

test("what only a phone needs stays lazy and within its isolated budget", () => {
  for (const name of ["PhoneAuthProvider", "RestoreBackup", "nativeLocalStore"])
    assert.equal(classifyAsset(`assets/${name}-Zz99.js`), "phone-only");
  const chunk = "assets/PhoneAuthProvider-Ij90Kl12.js";
  const oversized = validProductionAssets([
    { remove: chunk },
    {
      relativePath: "assets/PhoneAuthProvider-Zz99.js",
      rawBytes: raw(0.2),
      gzipBytes: gzip(PHONE_ONLY_GZIP_BUDGET_KIB + 1),
    },
  ]);
  expectFailure(oversized, validEntry, /phone-only assets exceed/iu);
  expectFailure(
    validProductionAssets([{ remove: chunk }]),
    validEntry,
    /phone-only chunks are missing/iu,
  );
  expectFailure(
    validProductionAssets(),
    new Set([...validEntry, chunk]),
    /must not be eagerly loaded/iu,
  );
});

test("native barcode stays lazy and within its isolated budget", () => {
  assert.ok(
    NATIVE_BARCODE_CHUNK_PATTERN.test("assets/native-barcode-Ef56Gh78.js"),
  );
  const oversized = validProductionAssets([
    { remove: "assets/native-barcode-Ef56Gh78.js" },
    {
      relativePath: "assets/native-barcode-Zz99.js",
      rawBytes: raw(0.1),
      gzipBytes: gzip(NATIVE_BARCODE_GZIP_BUDGET_KIB + 1),
    },
  ]);
  expectFailure(oversized, validEntry, /native barcode assets exceed/iu);
  expectFailure(
    validProductionAssets(),
    new Set([...validEntry, "assets/native-barcode-Ef56Gh78.js"]),
    /native barcode chunk must not be eagerly loaded/iu,
  );
});

test("parseInitialEntryFiles collects entry scripts and module preloads", () => {
  assert.deepEqual(
    [...validEntry].sort(),
    ["assets/index-CPWJcg_h.js", "assets/rolldown-runtime-DAXXjFlN.js"].sort(),
  );
});

test("a valid production build passes both the startup and OCR budgets", () => {
  const { failures } = evaluateBundle(validProductionAssets(), validEntry);
  assert.deepEqual(failures, []);
});

test("a non-OCR large JavaScript asset still trips the startup budget gate", () => {
  const { failures } = evaluateBundle(
    validProductionAssets([
      {
        relativePath: "assets/vendor-huge-Ab12Cd34.js",
        rawBytes: raw(1),
        gzipBytes: gzip(400),
      },
    ]),
    validEntry,
  );
  assert.ok(
    failures.some((failure) =>
      /startup javascript.*gzip budget/iu.test(failure),
    ),
    `expected a startup budget failure, got: ${failures.join(" | ")}`,
  );
});

test("a wrongly named large chunk cannot claim the OCR exemption", () => {
  const arbitrary = {
    relativePath: "assets/ocrengine-not-a-chunk-Zz99.js",
    rawBytes: raw(1),
    gzipBytes: gzip(500),
  };
  // The look-alike name must not match the deterministic OCR engine pattern.
  assert.ok(!OCR_ENGINE_CHUNK_PATTERN.test(arbitrary.relativePath));
  assert.equal(classifyAsset(arbitrary.relativePath), "startup-js");
  const { failures } = evaluateBundle(
    validProductionAssets([arbitrary]),
    validEntry,
  );
  assert.ok(
    failures.some((failure) =>
      /startup javascript.*gzip budget/iu.test(failure),
    ),
    `expected the arbitrary chunk to be counted as startup, got: ${failures.join(" | ")}`,
  );
});

test("the OCR raw runtime budget overflow fails", () => {
  const { failures } = evaluateBundle(
    validProductionAssets([
      {
        relativePath: "ocr/core/tesseract-core-oversized.wasm.js",
        rawBytes: raw(45),
        gzipBytes: raw(15),
      },
    ]),
    validEntry,
  );
  assert.ok(
    failures.some((failure) => /ocr runtime.*raw budget/iu.test(failure)),
    `expected an OCR raw budget failure, got: ${failures.join(" | ")}`,
  );
});

test("a missing expected OCR runtime asset fails", () => {
  for (const required of REQUIRED_OCR_RUNTIME_FILES) {
    const { failures } = evaluateBundle(
      validProductionAssets([{ remove: required }]),
      validEntry,
    );
    assert.ok(
      failures.some((failure) => failure.includes(required)),
      `expected a missing-asset failure for ${required}, got: ${failures.join(" | ")}`,
    );
  }
});

test("a missing deterministic OCR engine chunk fails", () => {
  const { failures } = evaluateBundle(
    validProductionAssets([{ remove: "assets/ocr-engine-CfwjXjA4.js" }]),
    validEntry,
  );
  assert.ok(
    failures.some((failure) => /ocr engine chunk.*missing/iu.test(failure)),
    `expected a missing OCR engine chunk failure, got: ${failures.join(" | ")}`,
  );
});

test("an eagerly loaded OCR engine chunk fails", () => {
  const eagerEntry = parseInitialEntryFiles(
    [
      '<script type="module" crossorigin src="/assets/index-CPWJcg_h.js"></script>',
      '<link rel="modulepreload" crossorigin href="/assets/ocr-engine-CfwjXjA4.js">',
    ].join("\n"),
  );
  const { failures } = evaluateBundle(validProductionAssets(), eagerEntry);
  assert.ok(
    failures.some((failure) => /ocr engine chunk.*eager/iu.test(failure)),
    `expected an eager OCR engine failure, got: ${failures.join(" | ")}`,
  );
});

test("the startup largest-asset budget is enforced independently of the total", () => {
  const { failures } = evaluateBundle(
    validProductionAssets([
      { remove: "assets/esm-ZcgBsFGn.js" },
      {
        relativePath: "assets/monolith-Aa11Bb22.js",
        rawBytes: raw(0.5),
        gzipBytes: gzip(171),
      },
    ]),
    validEntry,
  );
  assert.ok(
    failures.some((failure) => /largest asset/iu.test(failure)),
    `expected a largest-asset failure, got: ${failures.join(" | ")}`,
  );
});

test("budget constants match the documented performance envelope", () => {
  assert.equal(CSS_TOTAL_BUDGET_KIB, 30);
  assert.equal(STARTUP_JS_TOTAL_BUDGET_KIB, 374);
  assert.equal(STARTUP_JS_LARGEST_BUDGET_KIB, 170);
  assert.equal(OCR_RAW_TOTAL_BUDGET_MIB, 45);
});
