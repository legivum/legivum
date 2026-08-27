import { readdir, readFile } from "node:fs/promises";
import path from "node:path";
import { gzipSync } from "node:zlib";

const repositoryRoot = path.resolve(import.meta.dirname, "..");
const distributionDirectory = path.join(repositoryRoot, "apps", "web", "dist");
const budgetsInKibibytes = Object.freeze({
  ".css": 30,
  // M2's pinned IndexedDB adapter adds offline partitioning and transactional
  // storage. Keep the explained increase bounded instead of disabling the gate.
  ".js": 190,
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

  const compressedBytes = (
    await Promise.all(
      matchingFiles.map(async (file) => gzipSync(await readFile(file)).length),
    )
  ).reduce((total, bytes) => total + bytes, 0);
  const compressedKibibytes = compressedBytes / 1024;

  process.stdout.write(
    `${extension.slice(1).toUpperCase()} gzip total: ${compressedKibibytes.toFixed(1)} KiB / ${budget} KiB\n`,
  );

  if (compressedKibibytes > budget) {
    failures.push(
      `${extension} assets exceed the gzip budget by ${(compressedKibibytes - budget).toFixed(1)} KiB.`,
    );
  }
}

if (failures.length > 0) {
  failures.forEach((failure) => process.stderr.write(`${failure}\n`));
  process.exitCode = 1;
}
