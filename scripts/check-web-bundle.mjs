import { readdir, readFile } from "node:fs/promises";
import path from "node:path";
import { gzipSync } from "node:zlib";

const repositoryRoot = path.resolve(import.meta.dirname, "..");
const distributionDirectory = path.join(repositoryRoot, "apps", "web", "dist");
const budgetsInKibibytes = Object.freeze({
  ".css": 30,
  // M3 adds an on-demand ZXing camera decoder to the M2 PWA/IndexedDB bundle.
  // Keep the complete offline-capable JS payload bounded while the per-asset
  // ceiling below prevents the decoder from being folded into one monolith.
  ".js": 330,
});
const largestAssetBudgetsInKibibytes = Object.freeze({
  ".js": 170,
});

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

const outputFiles = await findFiles(distributionDirectory);
const failures = [];

for (const [extension, budget] of Object.entries(budgetsInKibibytes)) {
  const matchingFiles = outputFiles.filter(
    (file) => path.extname(file) === extension,
  );

  if (matchingFiles.length === 0) {
    failures.push(`No ${extension} production asset was generated.`);
    continue;
  }

  const compressedAssetBytes = await Promise.all(
    matchingFiles.map(async (file) => gzipSync(await readFile(file)).length),
  );
  const compressedBytes = compressedAssetBytes.reduce(
    (total, bytes) => total + bytes,
    0,
  );
  const compressedKibibytes = compressedBytes / 1024;

  process.stdout.write(
    `${extension.slice(1).toUpperCase()} gzip total: ${compressedKibibytes.toFixed(1)} KiB / ${budget} KiB\n`,
  );

  if (compressedKibibytes > budget) {
    failures.push(
      `${extension} assets exceed the gzip budget by ${(compressedKibibytes - budget).toFixed(1)} KiB.`,
    );
  }

  const largestAssetBudget = largestAssetBudgetsInKibibytes[extension];
  if (largestAssetBudget === undefined) continue;
  const largestCompressedBytes = Math.max(...compressedAssetBytes);
  const largestCompressedKibibytes = largestCompressedBytes / 1024;
  process.stdout.write(
    `${extension.slice(1).toUpperCase()} gzip largest asset: ${largestCompressedKibibytes.toFixed(1)} KiB / ${largestAssetBudget} KiB\n`,
  );
  if (largestCompressedKibibytes > largestAssetBudget) {
    failures.push(
      `${extension} largest asset exceeds the gzip budget by ${(largestCompressedKibibytes - largestAssetBudget).toFixed(1)} KiB.`,
    );
  }
}

if (failures.length > 0) {
  failures.forEach((failure) => process.stderr.write(`${failure}\n`));
  process.exitCode = 1;
}
