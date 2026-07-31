import assert from "node:assert/strict";
import { access, writeFile } from "node:fs/promises";
import path from "node:path";
import test from "node:test";

import {
  MAX_TRIVY_DATABASE_AGE_MS,
  TRIVY_IMAGE,
  DeploymentContractError,
  ProcessTimeoutError,
  completeScenarioRun,
  createComposeProjectName,
  runBoundedProcess,
  validateTrivyDatabaseMetadata,
  withTemporaryDirectory,
} from "../deployment/contract.mjs";

test("security scanner identity and database age are pinned", () => {
  assert.equal(
    TRIVY_IMAGE,
    "aquasec/trivy:0.70.0@sha256:be1190afcb28352bfddc4ddeb71470835d16462af68d310f9f4bca710961a41e",
  );
  assert.equal(MAX_TRIVY_DATABASE_AGE_MS, 24 * 60 * 60 * 1000);
});

test("Trivy database metadata accepts a fresh download and rejects stale or invalid input", () => {
  const now = new Date("2026-07-31T12:00:00.000Z");
  assert.deepEqual(
    validateTrivyDatabaseMetadata(
      { DownloadedAt: "2026-07-31T11:00:00.000Z" },
      now,
    ),
    {
      downloadedAt: "2026-07-31T11:00:00.000Z",
      ageMs: 60 * 60 * 1000,
    },
  );

  for (const metadata of [
    { DownloadedAt: "2026-07-30T11:59:59.999Z" },
    { DownloadedAt: "not-a-date" },
    { DownloadedAt: "2026-07-31T12:05:00.001Z" },
    {},
    null,
  ]) {
    assert.throws(
      () => validateTrivyDatabaseMetadata(metadata, now),
      DeploymentContractError,
    );
  }
});

test("Compose project names are bounded and contain no caller-controlled path syntax", () => {
  const name = createComposeProjectName({
    date: new Date("2026-07-31T12:34:56.789Z"),
    processId: 42,
    entropy: "A/B C_d.e:f",
  });

  assert.match(name, /^[a-z0-9][a-z0-9-]{0,62}$/);
  assert.equal(name.length <= 63, true);
  assert.equal(name.includes("/"), false);
  assert.equal(name.includes("_"), false);
});

test("scenario completion rejects zero assertions and any failed assertion", () => {
  assert.throws(() => completeScenarioRun([]), DeploymentContractError);
  assert.throws(
    () => completeScenarioRun([{ name: "ready", passed: false }]),
    DeploymentContractError,
  );
  assert.deepEqual(
    completeScenarioRun([
      { name: "ready", passed: true },
      { name: "restart", passed: true },
    ]),
    { assertionCount: 2 },
  );
});

test("temporary directories are removed after success and failure", async () => {
  let successfulPath;
  await withTemporaryDirectory(
    "legivum-contract-success-",
    async (directory) => {
      successfulPath = directory;
      await writeFile(path.join(directory, "proof.txt"), "proof\n");
    },
  );
  await assert.rejects(access(successfulPath));

  let failedPath;
  await assert.rejects(
    withTemporaryDirectory("legivum-contract-failure-", async (directory) => {
      failedPath = directory;
      throw new Error("expected fixture failure");
    }),
    /expected fixture failure/,
  );
  await assert.rejects(access(failedPath));
});

test("bounded processes preserve literal arguments and report non-zero exits", async () => {
  const literal = "value;echo-not-a-shell";
  const success = await runBoundedProcess(
    process.execPath,
    ["--eval", "process.stdout.write(process.argv[1])", literal],
    { timeoutMs: 2_000 },
  );
  assert.deepEqual(success, {
    exitCode: 0,
    signal: null,
    stdout: literal,
    stderr: "",
  });

  const failure = await runBoundedProcess(
    process.execPath,
    ["--eval", "process.stderr.write('failed'); process.exit(7)"],
    { timeoutMs: 2_000 },
  );
  assert.equal(failure.exitCode, 7);
  assert.equal(failure.stderr, "failed");
});

test("bounded processes terminate at the configured deadline", async () => {
  await assert.rejects(
    runBoundedProcess(
      process.execPath,
      ["--eval", "setInterval(() => {}, 1000)"],
      { timeoutMs: 50 },
    ),
    ProcessTimeoutError,
  );
});
