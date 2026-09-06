import { copyFile, mkdir, rm } from "node:fs/promises";
import { createRequire } from "node:module";
import path from "node:path";

const require = createRequire(import.meta.url);
const webRoot = path.resolve(import.meta.dirname, "../..");
const outputRoot = path.join(webRoot, "public", "ocr");

const tesseractRoot = path.dirname(
  require.resolve("tesseract.js/package.json"),
);
const coreRoot = path.dirname(
  require.resolve("tesseract.js-core/package.json", {
    paths: [path.dirname(tesseractRoot)],
  }),
);
const languageRoots = ["eng", "tur"].map((language) => ({
  language,
  root: path.dirname(
    require.resolve(`@tesseract.js-data/${language}/package.json`),
  ),
}));

await rm(outputRoot, { force: true, recursive: true });
await mkdir(path.join(outputRoot, "core"), { recursive: true });
await mkdir(path.join(outputRoot, "lang"), { recursive: true });

await copyFile(
  path.join(tesseractRoot, "dist", "worker.min.js"),
  path.join(outputRoot, "worker.min.js"),
);

for (const file of [
  "tesseract-core-lstm.wasm.js",
  "tesseract-core-simd-lstm.wasm.js",
  "tesseract-core-relaxedsimd-lstm.wasm.js",
]) {
  await copyFile(
    path.join(coreRoot, file),
    path.join(outputRoot, "core", file),
  );
}

for (const { language, root } of languageRoots) {
  await copyFile(
    path.join(root, "4.0.0_best_int", `${language}.traineddata.gz`),
    path.join(outputRoot, "lang", `${language}.traineddata.gz`),
  );
}

process.stdout.write("Prepared same-origin OCR runtime assets.\n");
