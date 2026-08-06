import assert from "node:assert/strict";
import {
  access,
  mkdir,
  mkdtemp,
  readFile,
  readdir,
  rename,
  rm,
  writeFile,
} from "node:fs/promises";
import { tmpdir } from "node:os";
import path from "node:path";
import test from "node:test";

import {
  DeploymentContractError,
  TRIVY_IMAGE,
  ACTIONLINT_IMAGE,
  ZIZMOR_IMAGE,
} from "../deployment/contract.mjs";
import {
  CANARY_REPORT_NAME,
  IMAGE_ALL_REPORT_NAME,
  IMAGE_FIXED_REPORT_NAME,
  MAX_METADATA_BYTES,
  MAX_REPORT_BYTES,
  REPOSITORY_REPORT_NAME,
  SCAN_CACHE_MOUNT,
  SCAN_CANARY_MOUNT,
  SCAN_IMAGE_TAR_MOUNT,
  SCAN_OUTPUT_MOUNT,
  SCAN_WORKSPACE_MOUNT,
  TRIVY_DB_REPOSITORY,
  TRIVY_VERSION,
  aggregateSanitizedFailures,
  assertScanExit,
  assertSupportedWorkspaceEntry,
  buildDatabaseEvidence,
  computeEffectiveWorkspaceFiles,
  coordinateSecurityRun,
  countHighCriticalVulnerabilities,
  countRepositoryFindings,
  createCanaryScanArguments,
  createDatabaseDownloadArguments,
  createImageAllScanArguments,
  createImageFixedScanArguments,
  createRepositoryScanArguments,
  createScannerRunArguments,
  evaluateSecurityFindings,
  finalizeStagedEvidence,
  parseNulSeparated,
  parseTrivyDatabaseMetadata,
  parseTrivyReport,
  passedSummary,
  reportHasSecretFinding,
  requireStepSuccess,
  selectUnpublishedEvidencePaths,
  stagedSummary,
  validateSecurityArtifactIdentifier,
  createWorkflowLintArguments,
  createWorkflowSecurityArguments,
  assertCleanWorkflowSecurityResult,
} from "../deployment/security.mjs";

// Builds a report string carrying the recognizable Trivy 0.70.0 envelope. Clean
// 0.70.0 output omits `Results` entirely, which the parser must still accept.
function report(overrides = {}) {
  return JSON.stringify({
    SchemaVersion: 2,
    Trivy: { Version: TRIVY_VERSION },
    ...overrides,
  });
}

// ---------------------------------------------------------------------------
// The mandated Trivy invocations are reproduced byte-for-byte.
// ---------------------------------------------------------------------------

test("repository scan reproduces the mandated fs secret/misconfig invocation", () => {
  assert.deepEqual(createRepositoryScanArguments(), [
    "fs",
    "--cache-dir",
    SCAN_CACHE_MOUNT,
    "--timeout",
    "10m",
    "--scanners",
    "secret,misconfig",
    "--severity",
    "HIGH,CRITICAL",
    "--exit-code",
    "1",
    "--format",
    "json",
    "--output",
    `${SCAN_OUTPUT_MOUNT}/${REPOSITORY_REPORT_NAME}`,
    SCAN_WORKSPACE_MOUNT,
  ]);
});

test("image fixed scan reproduces the mandated ignore-unfixed invocation", () => {
  assert.deepEqual(createImageFixedScanArguments(), [
    "image",
    "--cache-dir",
    SCAN_CACHE_MOUNT,
    "--timeout",
    "10m",
    "--input",
    SCAN_IMAGE_TAR_MOUNT,
    "--scanners",
    "vuln",
    "--severity",
    "HIGH,CRITICAL",
    "--ignore-unfixed",
    "--exit-code",
    "1",
    "--format",
    "json",
    "--output",
    `${SCAN_OUTPUT_MOUNT}/${IMAGE_FIXED_REPORT_NAME}`,
  ]);
});

test("image all scan reproduces the mandated non-failing invocation", () => {
  const args = createImageAllScanArguments();
  assert.deepEqual(args, [
    "image",
    "--cache-dir",
    SCAN_CACHE_MOUNT,
    "--timeout",
    "10m",
    "--input",
    SCAN_IMAGE_TAR_MOUNT,
    "--scanners",
    "vuln",
    "--severity",
    "HIGH,CRITICAL",
    "--exit-code",
    "0",
    "--format",
    "json",
    "--output",
    `${SCAN_OUTPUT_MOUNT}/${IMAGE_ALL_REPORT_NAME}`,
  ]);
  assert.equal(args.includes("--ignore-unfixed"), false);
});

test("database download pins a single explicit official DB repository", () => {
  assert.equal(TRIVY_DB_REPOSITORY, "ghcr.io/aquasecurity/trivy-db:2");
  assert.deepEqual(createDatabaseDownloadArguments(), [
    "image",
    "--cache-dir",
    SCAN_CACHE_MOUNT,
    "--download-db-only",
    "--db-repository",
    TRIVY_DB_REPOSITORY,
    "--timeout",
    "10m",
  ]);
  // The recorded evidence source must be the exact same single source.
  const evidence = buildDatabaseEvidence({
    scannerImage: TRIVY_IMAGE,
    databaseSource: TRIVY_DB_REPOSITORY,
    databaseSha256: "a".repeat(64),
    downloadedAt: "2026-08-01T06:15:18.031Z",
    databaseAgeMs: 1,
    scanStartedAt: "2026-08-01T06:15:00.000Z",
    scanCompletedAt: "2026-08-01T06:16:00.000Z",
  });
  assert.equal(evidence.databaseSource, TRIVY_DB_REPOSITORY);
});

test("canary scan runs the secret scanner over the isolated canary mount", () => {
  assert.deepEqual(createCanaryScanArguments(), [
    "fs",
    "--cache-dir",
    SCAN_CACHE_MOUNT,
    "--timeout",
    "10m",
    "--scanners",
    "secret",
    "--exit-code",
    "0",
    "--format",
    "json",
    "--output",
    `${SCAN_OUTPUT_MOUNT}/${CANARY_REPORT_NAME}`,
    SCAN_CANARY_MOUNT,
  ]);
});

// ---------------------------------------------------------------------------
// The scanner container wrapper: digest-pinned, unique name, read-only inputs,
// no Docker socket, shell-safe literal args.
// ---------------------------------------------------------------------------

test("scanner run arguments mount inputs read-only and never expose the Docker socket", () => {
  const args = createScannerRunArguments({
    containerName: "legivum-trivy-repo-abc123",
    cacheDir: "/tmp/legivum-security-xyz/cache",
    outputDir: "/tmp/legivum-security-xyz/output",
    readOnlyMounts: [
      {
        hostPath: "/tmp/legivum-security-xyz/workspace",
        containerPath: SCAN_WORKSPACE_MOUNT,
      },
    ],
    user: "1000:1000",
    trivyArguments: createRepositoryScanArguments(),
  });

  assert.deepEqual(args, [
    "run",
    "--rm",
    "--name",
    "legivum-trivy-repo-abc123",
    "--user",
    "1000:1000",
    "--volume",
    "/tmp/legivum-security-xyz/cache:/scan/cache",
    "--volume",
    "/tmp/legivum-security-xyz/output:/scan/output",
    "--volume",
    "/tmp/legivum-security-xyz/workspace:/workspace:ro",
    TRIVY_IMAGE,
    ...createRepositoryScanArguments(),
  ]);

  for (const arg of args) {
    assert.equal(arg.includes("docker.sock"), false);
  }
  const imageIndex = args.indexOf(TRIVY_IMAGE);
  assert.ok(imageIndex > 0);
  assert.equal(args[imageIndex + 1], "fs");
});

test("scanner run arguments omit --user when no user is supplied", () => {
  const args = createScannerRunArguments({
    containerName: "legivum-trivy-db-1",
    cacheDir: "/tmp/x/cache",
    outputDir: "/tmp/x/output",
    trivyArguments: createDatabaseDownloadArguments(),
  });
  assert.equal(args.includes("--user"), false);
  assert.equal(args[args.indexOf(TRIVY_IMAGE) + 1], "image");
});

test("scanner run arguments reject unsafe names and non-absolute mounts", () => {
  const base = {
    cacheDir: "/tmp/x/cache",
    outputDir: "/tmp/x/output",
    trivyArguments: ["fs", SCAN_WORKSPACE_MOUNT],
  };
  assert.throws(
    () =>
      createScannerRunArguments({ ...base, containerName: "bad name; rm -rf" }),
    DeploymentContractError,
  );
  assert.throws(
    () => createScannerRunArguments({ ...base, containerName: "" }),
    DeploymentContractError,
  );
  assert.throws(
    () =>
      createScannerRunArguments({
        ...base,
        containerName: "legivum-trivy-1",
        cacheDir: "relative/cache",
      }),
    DeploymentContractError,
  );
  assert.throws(
    () =>
      createScannerRunArguments({
        containerName: "legivum-trivy-1",
        cacheDir: "/tmp/x/cache",
        outputDir: "/tmp/x/output",
        readOnlyMounts: [
          { hostPath: "relative/ws", containerPath: SCAN_WORKSPACE_MOUNT },
        ],
        trivyArguments: ["fs", SCAN_WORKSPACE_MOUNT],
      }),
    DeploymentContractError,
  );
  assert.throws(
    () =>
      createScannerRunArguments({
        containerName: "legivum-trivy-1",
        cacheDir: "/tmp/x/cache",
        outputDir: "/tmp/x/output",
        user: "root",
        trivyArguments: ["fs", SCAN_WORKSPACE_MOUNT],
      }),
    DeploymentContractError,
  );
  assert.throws(
    () =>
      createScannerRunArguments({
        containerName: "legivum-trivy-1",
        cacheDir: "/tmp/x/cache",
        outputDir: "/tmp/x/output",
        trivyArguments: [],
      }),
    DeploymentContractError,
  );
});

// ---------------------------------------------------------------------------
// Finding 3a: a recognizable Trivy 0.70.0 envelope is required. `{}`, empty,
// wrong version, and malformed reports are rejected; clean output (no Results)
// is accepted.
// ---------------------------------------------------------------------------

test("parseTrivyReport requires the recognizable Trivy 0.70.0 envelope", () => {
  // Clean 0.70.0 output omits Results entirely.
  assert.deepEqual(parseTrivyReport(report()), { results: [] });
  assert.deepEqual(parseTrivyReport(report({ Results: [] })), { results: [] });

  for (const rejected of [
    "{}",
    "",
    "   ",
    JSON.stringify({ SchemaVersion: 2 }),
    JSON.stringify({ Trivy: { Version: TRIVY_VERSION } }),
    JSON.stringify({ SchemaVersion: 2, Trivy: { Version: "0.69.0" } }),
    JSON.stringify({ SchemaVersion: 2, Trivy: {} }),
    report({ Results: "nope" }),
    report({ Results: [42] }),
    report({ Results: [{ Vulnerabilities: "nope" }] }),
  ]) {
    assert.throws(() => parseTrivyReport(rejected), DeploymentContractError);
  }
});

test("parseTrivyReport enforces the size bound with a sanitized message", () => {
  const oversized = " ".repeat(MAX_REPORT_BYTES + 1);
  assert.throws(
    () => parseTrivyReport(oversized),
    (error) => {
      assert.ok(error instanceof DeploymentContractError);
      assert.match(error.message, /size bound/);
      return true;
    },
  );
});

test("parseTrivyReport normalizes finding arrays per result", () => {
  const parsed = parseTrivyReport(
    report({
      Results: [
        {
          Target: "ubuntu",
          Vulnerabilities: [{ Severity: "HIGH" }],
          Secrets: [],
        },
        { Target: "Dockerfile", Misconfigurations: [{ Severity: "CRITICAL" }] },
      ],
    }),
  );
  assert.equal(parsed.results.length, 2);
  assert.equal(parsed.results[0].vulnerabilities.length, 1);
  assert.equal(parsed.results[1].misconfigurations.length, 1);
});

// ---------------------------------------------------------------------------
// Finding 3b: exit codes are correlated with the gating finding count so a
// tooling failure can never pass.
// ---------------------------------------------------------------------------

test("assertScanExit accepts a correlated exit and rejects a contradiction", () => {
  // Clean gating scan: exit 0 expected.
  assert.doesNotThrow(() => assertScanExit("repository", 0, 0));
  // Findings present: exit 1 expected.
  assert.doesNotThrow(() => assertScanExit("image-fixed", 1, 1));
  // A findings-free scan that still exited 1 is a tooling failure, not clean.
  assert.throws(
    () => assertScanExit("repository", 1, 0),
    (error) => {
      assert.ok(error instanceof DeploymentContractError);
      assert.match(error.message, /repository/);
      assert.match(error.message, /1/);
      return true;
    },
  );
  // image-all / canary / db must exit exactly 0.
  assert.throws(
    () => assertScanExit("image-all", 1, 0),
    DeploymentContractError,
  );
  assert.throws(
    () => assertScanExit("database", 2, 0),
    DeploymentContractError,
  );
  assert.throws(
    () => assertScanExit("repository", null, 0),
    DeploymentContractError,
  );
});

// ---------------------------------------------------------------------------
// Finding 1 + 2: the effective workspace is tracked ∪ untracked-not-ignored,
// honoring deletions, with unsafe paths rejected. Step failures fail closed.
// ---------------------------------------------------------------------------

test("computeEffectiveWorkspaceFiles unions tracked and untracked, honoring deletions", () => {
  const files = computeEffectiveWorkspaceFiles({
    tracked: ["src/a.cs", "src/b.cs", "Dockerfile"],
    deleted: ["src/b.cs"],
    untracked: ["scripts/new.mjs", "src/a.cs"],
  });
  // Deleted tracked file is excluded; untracked is included; the modified
  // tracked file (present in both lists) appears once; result is sorted.
  assert.deepEqual(files, ["Dockerfile", "scripts/new.mjs", "src/a.cs"]);
});

test("computeEffectiveWorkspaceFiles rejects unsafe paths", () => {
  assert.throws(
    () =>
      computeEffectiveWorkspaceFiles({
        tracked: ["../escape"],
        deleted: [],
        untracked: [],
      }),
    DeploymentContractError,
  );
  assert.throws(
    () =>
      computeEffectiveWorkspaceFiles({
        tracked: ["/abs/path"],
        deleted: [],
        untracked: [],
      }),
    DeploymentContractError,
  );
});

test("parseNulSeparated splits a git -z listing and drops the trailing empty", () => {
  assert.deepEqual(parseNulSeparated("a\0b\0c\0"), ["a", "b", "c"]);
  assert.deepEqual(parseNulSeparated(""), []);
  assert.deepEqual(parseNulSeparated("only\0"), ["only"]);
});

test("requireStepSuccess fails closed on a non-zero preparation step without leaking", () => {
  const canary = "legivum-canary-deadbeef";
  assert.equal(
    requireStepSuccess({ exitCode: 0, stdout: "ok", stderr: "" }, "git-archive")
      .exitCode,
    0,
  );
  assert.throws(
    () =>
      requireStepSuccess(
        { exitCode: 128, stdout: "", stderr: `fatal ${canary} /abs/secret` },
        "git-archive",
      ),
    (error) => {
      assert.ok(error instanceof DeploymentContractError);
      assert.ok(!error.message.includes(canary));
      assert.ok(!error.message.includes("/abs/secret"));
      assert.match(error.message, /git-archive/);
      assert.match(error.message, /128/);
      return true;
    },
  );
});

// ---------------------------------------------------------------------------
// Finding counts and gate evaluation.
// ---------------------------------------------------------------------------

test("countRepositoryFindings sums secrets and misconfigurations across results", () => {
  const parsed = parseTrivyReport(
    report({
      Results: [
        { Secrets: [{ RuleID: "a" }], Misconfigurations: [{ ID: "x" }] },
        { Secrets: [{ RuleID: "b" }] },
      ],
    }),
  );
  assert.deepEqual(countRepositoryFindings(parsed), {
    secrets: 2,
    misconfigurations: 1,
  });
});

test("countHighCriticalVulnerabilities counts only HIGH and CRITICAL", () => {
  const parsed = parseTrivyReport(
    report({
      Results: [
        {
          Vulnerabilities: [
            { Severity: "CRITICAL" },
            { Severity: "HIGH" },
            { Severity: "MEDIUM" },
            { Severity: "high" },
          ],
        },
      ],
    }),
  );
  assert.equal(countHighCriticalVulnerabilities(parsed), 3);
});

test("reportHasSecretFinding detects the presence of any secret", () => {
  assert.equal(
    reportHasSecretFinding(
      parseTrivyReport(
        report({ Results: [{ Secrets: [{ RuleID: "private-key" }] }] }),
      ),
    ),
    true,
  );
  assert.equal(reportHasSecretFinding(parseTrivyReport(report())), false);
});

test("evaluateSecurityFindings gates secrets, misconfig, and fixed vulnerabilities", () => {
  const clean = evaluateSecurityFindings({
    repository: parseTrivyReport(report()),
    imageFixed: parseTrivyReport(report()),
    imageAll: parseTrivyReport(
      report({ Results: [{ Vulnerabilities: [{ Severity: "HIGH" }] }] }),
    ),
  });
  assert.equal(
    clean.assertions.every((assertion) => assertion.passed),
    true,
  );
  assert.equal(clean.summary.imageUnfixedHighCritical, 1);
  assert.equal(clean.summary.imageFixedHighCritical, 0);

  const dirty = evaluateSecurityFindings({
    repository: parseTrivyReport(
      report({ Results: [{ Secrets: [{ RuleID: "aws" }] }] }),
    ),
    imageFixed: parseTrivyReport(
      report({ Results: [{ Vulnerabilities: [{ Severity: "CRITICAL" }] }] }),
    ),
    imageAll: parseTrivyReport(
      report({ Results: [{ Vulnerabilities: [{ Severity: "CRITICAL" }] }] }),
    ),
  });
  const failed = new Set(
    dirty.assertions.filter((a) => !a.passed).map((a) => a.name),
  );
  assert.ok(failed.has("repository-has-no-high-or-critical-secrets"));
  assert.ok(failed.has("image-has-no-fixed-high-or-critical-vulnerabilities"));
});

test("evaluateSecurityFindings summary carries only sanitized numeric counts", () => {
  const { summary } = evaluateSecurityFindings({
    repository: parseTrivyReport(report()),
    imageFixed: parseTrivyReport(report()),
    imageAll: parseTrivyReport(report()),
  });
  for (const value of Object.values(summary)) {
    assert.equal(typeof value, "number");
  }
});

// ---------------------------------------------------------------------------
// Finding 4: the persisted DB evidence is validated and sanitized.
// ---------------------------------------------------------------------------

test("buildDatabaseEvidence assembles validated, sanitized DB evidence", () => {
  const evidence = buildDatabaseEvidence({
    scannerImage: TRIVY_IMAGE,
    databaseSource: "default",
    databaseSha256: "a".repeat(64),
    downloadedAt: "2026-08-01T06:15:18.031Z",
    databaseAgeMs: 633,
    scanStartedAt: "2026-08-01T06:15:00.000Z",
    scanCompletedAt: "2026-08-01T06:16:00.000Z",
  });
  assert.equal(evidence.scanner, TRIVY_IMAGE);
  assert.equal(evidence.databaseSource, "default");
  assert.equal(evidence.databaseSha256, "a".repeat(64));
  assert.equal(evidence.downloadedAt, "2026-08-01T06:15:18.031Z");
  assert.equal(evidence.databaseAgeMs, 633);
  assert.ok(evidence.scanStartedAt < evidence.scanCompletedAt);
});

test("buildDatabaseEvidence rejects a malformed digest or missing fields", () => {
  const valid = {
    scannerImage: TRIVY_IMAGE,
    databaseSource: "default",
    databaseSha256: "a".repeat(64),
    downloadedAt: "2026-08-01T06:15:18.031Z",
    databaseAgeMs: 633,
    scanStartedAt: "2026-08-01T06:15:00.000Z",
    scanCompletedAt: "2026-08-01T06:16:00.000Z",
  };
  assert.throws(
    () => buildDatabaseEvidence({ ...valid, databaseSha256: "not-a-digest" }),
    DeploymentContractError,
  );
  assert.throws(
    () => buildDatabaseEvidence({ ...valid, databaseSource: "" }),
    DeploymentContractError,
  );
  assert.throws(
    () => buildDatabaseEvidence({ ...valid, databaseAgeMs: -1 }),
    DeploymentContractError,
  );
});

// ---------------------------------------------------------------------------
// Finding 3 (minor): the workspace copy fails closed on an unsupported entry.
// ---------------------------------------------------------------------------

test("assertSupportedWorkspaceEntry accepts files and symlinks, rejects other nodes", () => {
  const symlink = { isSymbolicLink: () => true, isFile: () => false };
  const file = { isSymbolicLink: () => false, isFile: () => true };
  const directory = { isSymbolicLink: () => false, isFile: () => false };
  assert.equal(assertSupportedWorkspaceEntry(symlink), "symlink");
  assert.equal(assertSupportedWorkspaceEntry(file), "file");
  assert.throws(
    () => assertSupportedWorkspaceEntry(directory),
    (error) => {
      assert.ok(error instanceof DeploymentContractError);
      // Sanitized: no path is embedded.
      assert.equal(error.message.includes("/"), false);
      return true;
    },
  );
});

// ---------------------------------------------------------------------------
// aggregateSanitizedFailures folds failures into one sanitized error.
// ---------------------------------------------------------------------------

test("aggregateSanitizedFailures folds only sanitized messages and drops empties", () => {
  assert.equal(aggregateSanitizedFailures([null, undefined]), null);
  const canary = "legivum-canary-cafe";
  const aggregate = aggregateSanitizedFailures([
    new DeploymentContractError("primary scan failed: repository"),
    new Error(`raw ${canary} /home/op/secret`),
    new DeploymentContractError("cleanup failed: temp"),
  ]);
  assert.ok(aggregate instanceof DeploymentContractError);
  assert.match(aggregate.message, /primary scan failed: repository/);
  assert.match(aggregate.message, /cleanup failed: temp/);
  assert.equal(aggregate.message.includes(canary), false);
  assert.equal(aggregate.message.includes("/home/op/secret"), false);
});

// ---------------------------------------------------------------------------
// Finding 1 (major): a passed final artifact appears only after every required
// cleanup succeeds. Fault injection drives every ordering path.
// ---------------------------------------------------------------------------

function coordinatorSpies(overrides = {}) {
  const calls = [];
  const track =
    (name, impl) =>
    async (...args) => {
      calls.push(name);
      return impl ? impl(...args) : undefined;
    };
  let staging = true;
  const spies = {
    calls,
    scanToStaging: track(
      "scan",
      overrides.scanToStaging ?? (() => ({ passed: true })),
    ),
    cleanup: track("cleanup", overrides.cleanup),
    getArtifactIdentifier:
      overrides.getArtifactIdentifier ??
      (() =>
        Object.hasOwn(overrides, "artifactIdentifier")
          ? overrides.artifactIdentifier
          : "artifacts/security/run-1"),
    finalize: track(
      "finalize",
      overrides.finalize ??
        (() => {
          staging = false;
        }),
    ),
    discardStaging: track(
      "discard",
      overrides.discardStaging ??
        (() => {
          staging = false;
        }),
    ),
    hasStaging: () => staging,
  };
  return spies;
}

test("coordinateSecurityRun finalizes exactly one artifact only on the full success path", async () => {
  const s = coordinatorSpies();
  const result = await coordinateSecurityRun(s);
  assert.deepEqual(result, {
    artifact: "artifacts/security/run-1",
    summary: { passed: true },
  });
  assert.equal(s.calls.filter((c) => c === "finalize").length, 1);
  assert.equal(s.calls.includes("discard"), false);
  // Cleanup precedes finalize.
  assert.ok(s.calls.indexOf("cleanup") < s.calls.indexOf("finalize"));
});

test("coordinateSecurityRun leaves no passed artifact when cleanup fails", async () => {
  const s = coordinatorSpies({
    cleanup: () => {
      throw new DeploymentContractError("cleanup failed: image");
    },
  });
  await assert.rejects(coordinateSecurityRun(s), (error) => {
    assert.match(error.message, /cleanup failed: image/);
    return true;
  });
  // Finalize never ran; staging was discarded instead.
  assert.equal(s.calls.includes("finalize"), false);
  assert.equal(s.calls.includes("discard"), true);
});

test("coordinateSecurityRun reports both primary and cleanup failures and discards", async () => {
  const s = coordinatorSpies({
    scanToStaging: () => {
      throw new DeploymentContractError("primary scan failed: repository");
    },
    cleanup: () => {
      throw new DeploymentContractError("cleanup failed: temp");
    },
  });
  await assert.rejects(coordinateSecurityRun(s), (error) => {
    assert.match(error.message, /primary scan failed: repository/);
    assert.match(error.message, /cleanup failed: temp/);
    return true;
  });
  assert.equal(s.calls.includes("finalize"), false);
  assert.equal(s.calls.includes("discard"), true);
});

test("coordinateSecurityRun surfaces a finalize failure and still discards", async () => {
  const s = coordinatorSpies({
    finalize: () => {
      throw new DeploymentContractError("finalize failed: rename");
    },
  });
  await assert.rejects(coordinateSecurityRun(s), /finalize failed: rename/);
  assert.equal(s.calls.includes("discard"), true);
});

test("coordinateSecurityRun does not swallow a staging-discard failure", async () => {
  const s = coordinatorSpies({
    cleanup: () => {
      throw new DeploymentContractError("cleanup failed: container");
    },
    discardStaging: () => {
      throw new DeploymentContractError("discard failed: staging");
    },
  });
  await assert.rejects(coordinateSecurityRun(s), (error) => {
    assert.match(error.message, /cleanup failed: container/);
    assert.match(error.message, /discard failed: staging/);
    return true;
  });
});

test("coordinateSecurityRun skips discard when no staging exists after a primary failure", async () => {
  const s = coordinatorSpies({
    scanToStaging: () => {
      throw new DeploymentContractError("primary scan failed: build");
    },
  });
  s.hasStaging = () => false;
  await assert.rejects(coordinateSecurityRun(s), /primary scan failed: build/);
  assert.equal(s.calls.includes("discard"), false);
  // Cleanup is still attempted despite the primary failure.
  assert.equal(s.calls.includes("cleanup"), true);
});

test("staged evidence is never labelled passed; only finalization is passed", () => {
  const staged = stagedSummary({ a: 1 });
  assert.equal(staged.status, "staged");
  assert.notEqual(staged.status, "passed");
  assert.equal(staged.a, 1);
  const passed = passedSummary({ a: 1 });
  assert.equal(passed.status, "passed");
  assert.equal(passed.a, 1);
  assert.equal(stagedSummary({ status: "passed" }).status, "staged");
  assert.equal(passedSummary({ status: "failed" }).status, "passed");
});

test("security artifact identifiers use the exact repository-relative shape", () => {
  assert.equal(
    validateSecurityArtifactIdentifier("artifacts/security/2026-08-01-p123"),
    "artifacts/security/2026-08-01-p123",
  );
  for (const value of [
    null,
    "",
    " ",
    ".",
    "artifacts/security/.",
    "artifacts/security/..",
    "../outside",
    "artifacts/security/../outside",
    "/artifacts/security/run-1",
    "C:\\artifacts\\security\\run-1",
    "artifacts\\security\\run-1",
    "artifacts/security/run/child",
    "artifacts/security/run\0id",
    "artifacts/security/run\nid",
  ]) {
    assert.throws(
      () => validateSecurityArtifactIdentifier(value),
      DeploymentContractError,
      String(value),
    );
  }
});

test("unpublished cleanup selects only paths owned by the current run", () => {
  const state = {
    stagingDir: "/repo/artifacts/security/.staging-current",
    finalDir: "/repo/artifacts/security/existing-run",
    candidatePath: "/repo/artifacts/.security-summary-existing.tmp",
  };
  assert.deepEqual(
    selectUnpublishedEvidencePaths({
      ...state,
      ownsFinal: false,
      ownsCandidate: false,
    }),
    [state.stagingDir],
  );
  assert.deepEqual(
    selectUnpublishedEvidencePaths({
      ...state,
      ownsFinal: true,
      ownsCandidate: true,
    }),
    [state.stagingDir, state.finalDir, state.candidatePath],
  );
});

test("coordinateSecurityRun fails closed when a resolved scan staged nothing", async () => {
  const s = coordinatorSpies();
  s.hasStaging = () => false; // scan resolved but produced no staging
  await assert.rejects(coordinateSecurityRun(s), (error) => {
    assert.ok(error instanceof DeploymentContractError);
    assert.match(error.message, /without staged evidence/i);
    return true;
  });
  assert.equal(s.calls.includes("cleanup"), true); // cleanup still attempted
  assert.equal(s.calls.includes("finalize"), false);
  assert.equal(s.calls.includes("discard"), false); // nothing to discard
});

test("coordinateSecurityRun validates the intended artifact before finalization and discards", async () => {
  for (const bad of [null, "", "   ", "../outside", "/tmp/private/run"]) {
    const s = coordinatorSpies({
      artifactIdentifier: bad,
      finalize: () => {
        throw new Error("finalize must not run");
      },
    });
    await assert.rejects(coordinateSecurityRun(s), (error) => {
      assert.ok(error instanceof DeploymentContractError);
      assert.match(error.message, /artifact identifier is invalid/);
      return true;
    });
    assert.equal(s.calls.includes("finalize"), false);
    assert.equal(s.calls.includes("discard"), true);
  }
});

// Recursively walks a failed-run directory tree and asserts that NO surviving
// summary-like JSON file claims `status: "passed"`, regardless of whether a
// failed reveal left it under a staging path or a final path.
async function assertNoJsonClaimsPassed(base) {
  const entries = await readdir(base, { withFileTypes: true });
  for (const entry of entries) {
    const full = path.join(base, entry.name);
    if (entry.isDirectory()) {
      await assertNoJsonClaimsPassed(full);
    } else {
      let parsed;
      try {
        parsed = JSON.parse(await readFile(full, "utf8"));
      } catch {
        continue;
      }
      assert.notEqual(
        parsed?.status,
        "passed",
        `${full} unexpectedly claims passed`,
      );
    }
  }
}

// Mirrors the orchestrator's real stage/finalize/discard fs semantics using the
// PRODUCTION `finalizeStagedEvidence`: staging summary is "staged" and only a
// successfully revealed final path ever contains "passed".
function fsScenario(
  base,
  id,
  { failCleanup = false, failDiscard = false, finalDir } = {},
) {
  const stagingDir = path.join(base, `.staging-${id}`);
  const effectiveFinalDir = finalDir ?? path.join(base, `run-${id}`);
  const state = { dir: null };
  const artifactIdentifier = `artifacts/security/run-${id}`;
  return {
    stagingDir,
    finalDir: effectiveFinalDir,
    closures: {
      scanToStaging: async () => {
        await mkdir(stagingDir);
        await writeFile(
          path.join(stagingDir, "summary.json"),
          JSON.stringify(stagedSummary({ n: 1 }), null, 2),
        );
        state.dir = stagingDir;
        return { n: 1 };
      },
      cleanup: async () => {
        if (failCleanup) {
          throw new DeploymentContractError("cleanup failed: image");
        }
      },
      getArtifactIdentifier: () => artifactIdentifier,
      finalize: async (intendedArtifact) => {
        assert.equal(intendedArtifact, artifactIdentifier);
        await finalizeStagedEvidence({
          stagingDir: state.dir,
          finalDir: effectiveFinalDir,
          summary: { n: 1 },
        });
        state.dir = null;
      },
      discardStaging: async () => {
        if (failDiscard) {
          throw new DeploymentContractError("discard failed: staging");
        }
        await rm(state.dir, { recursive: true, force: true });
      },
      hasStaging: () => state.dir !== null,
    },
  };
}

test("finalizeStagedEvidence publishes passed only at the final path and reverts on a summary-swap failure", async () => {
  const base = await mkdtemp(path.join(tmpdir(), "legivum-final-"));
  try {
    // Success: staging becomes a final passed artifact; no staging remains.
    const stagingA = path.join(base, ".staging-a");
    const finalA = path.join(base, "run-a");
    await mkdir(stagingA);
    await writeFile(
      path.join(stagingA, "summary.json"),
      JSON.stringify(stagedSummary({ n: 1 })),
    );
    await finalizeStagedEvidence({
      stagingDir: stagingA,
      finalDir: finalA,
      summary: { n: 1 },
    });
    assert.equal(
      JSON.parse(await readFile(path.join(finalA, "summary.json"), "utf8"))
        .status,
      "passed",
    );
    await assert.rejects(access(stagingA));
    await rm(finalA, { recursive: true, force: true });

    // If the atomic status transition fails after directory reveal, successful
    // rollback removes the final path and the prepared summary outside the
    // artifact namespace.
    const stagingB = path.join(base, ".staging-b");
    const finalB = path.join(base, "run-b");
    const passedCandidateB = path.join(base, ".passed-summary-b.tmp");
    await mkdir(stagingB);
    await writeFile(
      path.join(stagingB, "summary.json"),
      JSON.stringify(stagedSummary({ n: 1 })),
    );
    let renameCalls = 0;
    await assert.rejects(
      finalizeStagedEvidence({
        stagingDir: stagingB,
        finalDir: finalB,
        summary: { n: 1 },
        passedSummaryPath: passedCandidateB,
        rename: async (from, to) => {
          renameCalls += 1;
          if (renameCalls === 2) {
            throw new DeploymentContractError("rename failed: summary swap");
          }
          await rename(from, to);
        },
      }),
      /rename failed: summary swap/,
    );
    await assert.rejects(access(finalB));
    await assert.rejects(access(passedCandidateB));
    await assertNoJsonClaimsPassed(base);

    // If rollback itself fails, both failures surface and the revealed final
    // directory contains only its original staged summary (no passed temp).
    const stagingC = path.join(base, ".staging-c");
    const finalC = path.join(base, "run-c");
    const passedCandidateC = path.join(base, ".passed-summary-c.tmp");
    await mkdir(stagingC);
    await writeFile(
      path.join(stagingC, "summary.json"),
      JSON.stringify(stagedSummary({ n: 1 })),
    );
    renameCalls = 0;
    await assert.rejects(
      finalizeStagedEvidence({
        stagingDir: stagingC,
        finalDir: finalC,
        summary: { n: 1 },
        passedSummaryPath: passedCandidateC,
        rename: async (from, to) => {
          renameCalls += 1;
          if (renameCalls === 2) {
            throw new DeploymentContractError("rename failed: summary swap");
          }
          await rename(from, to);
        },
        rm: async () => {
          throw new DeploymentContractError("rollback failed: final directory");
        },
      }),
      (error) => {
        assert.match(error.message, /rename failed: summary swap/);
        assert.match(error.message, /rollback failed: final directory/);
        return true;
      },
    );
    assert.deepEqual(await readdir(finalC), ["summary.json"]);
    await assert.rejects(access(passedCandidateC));
    await assertNoJsonClaimsPassed(base);
  } finally {
    await rm(base, { recursive: true, force: true });
  }
});

test("finalize ownership preserves a colliding artifact and retries candidate cleanup", async () => {
  const base = await mkdtemp(path.join(tmpdir(), "legivum-ownership-"));
  try {
    // A failed directory reveal never grants ownership of a pre-existing final
    // artifact, so subsequent failure cleanup must preserve its sentinel.
    const collisionStaging = path.join(base, ".staging-collision");
    const collisionFinal = path.join(base, "existing-run");
    const collisionCandidate = path.join(
      base,
      ".security-summary-collision.tmp",
    );
    await mkdir(collisionStaging);
    await mkdir(collisionFinal); // Empty targets are replaceable by POSIX rename.
    await writeFile(
      path.join(collisionStaging, "summary.json"),
      JSON.stringify(stagedSummary({})),
    );
    const collisionOwnership = { ownsFinal: false, ownsCandidate: false };
    await assert.rejects(
      finalizeStagedEvidence({
        stagingDir: collisionStaging,
        finalDir: collisionFinal,
        summary: {},
        passedSummaryPath: collisionCandidate,
        onCandidateOwned: () => {
          collisionOwnership.ownsCandidate = true;
        },
        onFinalOwned: () => {
          collisionOwnership.ownsFinal = true;
        },
      }),
    );
    const collisionTargets = selectUnpublishedEvidencePaths({
      stagingDir: collisionStaging,
      finalDir: collisionFinal,
      candidatePath: collisionCandidate,
      ...collisionOwnership,
    });
    for (const target of collisionTargets) {
      await rm(target, { recursive: true, force: true });
    }
    assert.deepEqual(await readdir(collisionFinal), []);

    // If helper-level candidate unlink fails after a summary swap failure, its
    // ownership callback lets runner-level cleanup find and remove it.
    const retryStaging = path.join(base, ".staging-retry");
    const retryFinal = path.join(base, "retry-run");
    const retryCandidate = path.join(base, ".security-summary-retry.tmp");
    await mkdir(retryStaging);
    await writeFile(
      path.join(retryStaging, "summary.json"),
      JSON.stringify(stagedSummary({})),
    );
    const retryOwnership = { ownsFinal: false, ownsCandidate: false };
    let renameCalls = 0;
    await assert.rejects(
      finalizeStagedEvidence({
        stagingDir: retryStaging,
        finalDir: retryFinal,
        summary: {},
        passedSummaryPath: retryCandidate,
        rename: async (from, to) => {
          renameCalls += 1;
          if (renameCalls === 2) {
            throw new DeploymentContractError("rename failed: summary swap");
          }
          await rename(from, to);
        },
        unlink: async () => {
          throw new DeploymentContractError("unlink failed: candidate");
        },
        onCandidateOwned: () => {
          retryOwnership.ownsCandidate = true;
        },
        onFinalOwned: () => {
          retryOwnership.ownsFinal = true;
        },
      }),
      (error) => {
        assert.match(error.message, /rename failed: summary swap/);
        assert.match(error.message, /unlink failed: candidate/);
        return true;
      },
    );
    assert.equal(
      JSON.parse(await readFile(retryCandidate, "utf8")).status,
      "passed",
    );
    const retryTargets = selectUnpublishedEvidencePaths({
      stagingDir: retryStaging,
      finalDir: retryFinal,
      candidatePath: retryCandidate,
      ...retryOwnership,
    });
    for (const target of retryTargets) {
      await rm(target, { recursive: true, force: true });
    }
    await assert.rejects(access(retryCandidate));
    await assert.rejects(access(retryFinal));
    await assertNoJsonClaimsPassed(base);
  } finally {
    await rm(base, { recursive: true, force: true });
  }
});

test("coordinateSecurityRun (real fs): reveal failure + discard failure never leaves a passed staging", async () => {
  const base = await mkdtemp(path.join(tmpdir(), "legivum-coord-"));
  try {
    // The final directory's parent does not exist, so the reveal (dir rename)
    // fails; discard also fails. The staging directory survives.
    const scenario = fsScenario(base, "a", {
      failDiscard: true,
      finalDir: path.join(base, "missing-parent", "run-a"),
    });
    await assert.rejects(coordinateSecurityRun(scenario.closures), (error) => {
      assert.match(error.message, /discard failed: staging/);
      return true;
    });
    // The staging survived but must NOT claim passed, and no passed summary may
    // exist anywhere under the tree.
    const summary = JSON.parse(
      await readFile(path.join(scenario.stagingDir, "summary.json"), "utf8"),
    );
    assert.equal(summary.status, "staged");
    await assertNoJsonClaimsPassed(base);
  } finally {
    await rm(base, { recursive: true, force: true });
  }
});

test("coordinateSecurityRun (real fs): cleanup+discard failure leaves a non-passed staging and no final artifact", async () => {
  const base = await mkdtemp(path.join(tmpdir(), "legivum-coord-"));
  try {
    const scenario = fsScenario(base, "a", {
      failCleanup: true,
      failDiscard: true,
    });
    await assert.rejects(coordinateSecurityRun(scenario.closures), (error) => {
      assert.match(error.message, /cleanup failed: image/);
      assert.match(error.message, /discard failed: staging/);
      return true;
    });
    await assert.rejects(access(scenario.finalDir));
    const summary = JSON.parse(
      await readFile(path.join(scenario.stagingDir, "summary.json"), "utf8"),
    );
    assert.equal(summary.status, "staged");
    await assertNoJsonClaimsPassed(base);
  } finally {
    await rm(base, { recursive: true, force: true });
  }
});

test("coordinateSecurityRun (real fs): success atomically publishes a passed final artifact with no staging left", async () => {
  const base = await mkdtemp(path.join(tmpdir(), "legivum-coord-"));
  try {
    const scenario = fsScenario(base, "b");
    const result = await coordinateSecurityRun(scenario.closures);
    assert.equal(result.artifact, "artifacts/security/run-b");
    const summary = JSON.parse(
      await readFile(path.join(scenario.finalDir, "summary.json"), "utf8"),
    );
    assert.equal(summary.status, "passed");
    await assert.rejects(access(scenario.stagingDir));
  } finally {
    await rm(base, { recursive: true, force: true });
  }
});

// ---------------------------------------------------------------------------
// Database metadata parsing is size-bounded before age validation.
// ---------------------------------------------------------------------------

test("parseTrivyDatabaseMetadata enforces its size bound and JSON shape", () => {
  const meta = parseTrivyDatabaseMetadata(
    JSON.stringify({ DownloadedAt: "2026-08-01T06:15:18.031Z" }),
  );
  assert.equal(meta.DownloadedAt, "2026-08-01T06:15:18.031Z");

  assert.throws(
    () => parseTrivyDatabaseMetadata(" ".repeat(MAX_METADATA_BYTES + 1)),
    /size bound/,
  );
  assert.throws(
    () => parseTrivyDatabaseMetadata("not json"),
    DeploymentContractError,
  );
});

const WF = [".github/workflows/ci.yml"];

test("the workflow linter runs sandboxed and pinned", () => {
  const args = createWorkflowLintArguments({
    containerName: "legivum-trivy-actionlint-abc123",
    workspaceDir: "/tmp/legivum-workspace",
    user: "1001:1001",
    workflowFiles: [".github/workflows/ci.yml"],
  });

  // Files are passed explicitly. actionlint's auto-discovery walks up looking
  // for a Git repository and exits 3 when it finds none, and the effective
  // workspace is a materialized copy that deliberately carries no .git.
  assert.ok(args.includes(".github/workflows/ci.yml"));

  // The workspace lives under a 0700 mkdtemp directory, so the linter must run
  // as the host uid that owns it. A hardcoded uid cannot traverse it and the
  // gate fails for the wrong reason, which is exactly what happened on a runner
  // whose uid was not 1000.
  assert.ok(args.includes("--user") && args.includes("1001:1001"));

  // Pinned by digest like the vulnerability scanner: a swapped linter must not
  // be able to pass a broken workflow.
  assert.ok(args.includes(ACTIONLINT_IMAGE));
  assert.match(ACTIONLINT_IMAGE, /@sha256:[0-9a-f]{64}$/);

  // The linter only reads files, so it gets no network, no writable root and a
  // non-root user, and the workspace is mounted read-only.
  assert.ok(args.includes("--network") && args.includes("none"));
  assert.ok(args.includes("--read-only"));
  assert.ok(args.includes("/tmp/legivum-workspace:/repo:ro"));
  assert.equal(args.includes("--privileged"), false);
  assert.equal(
    args.some((value) => value.includes("docker.sock")),
    false,
    "the linter must never receive the Docker socket",
  );

  for (const invalid of [
    { containerName: "bad name", workspaceDir: "/tmp/x", workflowFiles: WF },
    {
      containerName: "legivum-actionlint",
      workspaceDir: "relative/path",
      workflowFiles: WF,
    },
    {
      containerName: "legivum-actionlint",
      workspaceDir: 42,
      workflowFiles: WF,
    },
    {
      containerName: "legivum-actionlint",
      workspaceDir: "/tmp/x",
      user: "root",
      workflowFiles: WF,
    },
    // No workflow file at all would silently lint nothing.
    {
      containerName: "legivum-actionlint",
      workspaceDir: "/tmp/x",
      workflowFiles: [],
    },
    // Path traversal or a file outside .github/workflows must be refused.
    {
      containerName: "legivum-actionlint",
      workspaceDir: "/tmp/x",
      workflowFiles: ["../../etc/passwd"],
    },
    {
      containerName: "legivum-actionlint",
      workspaceDir: "/tmp/x",
      workflowFiles: [".github/workflows/../../evil.yml"],
    },
  ]) {
    assert.throws(
      () => createWorkflowLintArguments(invalid),
      DeploymentContractError,
      `must reject ${JSON.stringify(invalid)}`,
    );
  }
});

test("the workflow security scanner is immutable, offline, strict and sandboxed", () => {
  const args = createWorkflowSecurityArguments({
    containerName: "legivum-trivy-zizmor-abc123",
    workspaceDir: "/tmp/legivum-workspace",
    user: "1001:1001",
    workflowFiles: WF,
  });

  assert.equal(
    ZIZMOR_IMAGE,
    "ghcr.io/zizmorcore/zizmor:1.29.0@sha256:863026d54f91271b10b60b67ad8054cb37120167e162482597db102b3026a284",
  );
  assert.ok(args.includes(ZIZMOR_IMAGE));
  assert.ok(args.includes("--offline"));
  assert.ok(args.includes("--strict-collection"));
  assert.ok(args.includes("--no-config"));
  assert.ok(args.includes("--no-ignores"));
  assert.ok(args.includes("--network") && args.includes("none"));
  assert.ok(args.includes("--read-only"));
  assert.ok(args.includes("no-new-privileges"));
  assert.ok(args.includes("--cap-drop") && args.includes("ALL"));
  assert.ok(args.includes("--user") && args.includes("1001:1001"));
  assert.ok(args.includes("/tmp/legivum-workspace:/repo:ro"));
  assert.equal(
    args.some((value) => value.includes("docker.sock")),
    false,
  );

  for (const invalid of [
    { containerName: "bad name", workspaceDir: "/tmp/x", workflowFiles: WF },
    {
      containerName: "legivum-zizmor",
      workspaceDir: "relative",
      workflowFiles: WF,
    },
    {
      containerName: "legivum-zizmor",
      workspaceDir: "/tmp/x",
      user: "root",
      workflowFiles: WF,
    },
    {
      containerName: "legivum-zizmor",
      workspaceDir: "/tmp/x",
      workflowFiles: [],
    },
  ]) {
    assert.throws(
      () => createWorkflowSecurityArguments(invalid),
      DeploymentContractError,
    );
  }
});

test("workflow security results fail closed without exposing scanner content", () => {
  assert.equal(
    assertCleanWorkflowSecurityResult({
      exitCode: 0,
      stdout: "[]",
      stderr: "",
    }),
    true,
  );
  const secret = "review-secret-canary";
  assert.throws(
    () =>
      assertCleanWorkflowSecurityResult({
        exitCode: 13,
        stdout: JSON.stringify([
          { path: "/private/workflow.yml", content: secret },
        ]),
        stderr: secret,
      }),
    (error) =>
      !error.message.includes(secret) &&
      !error.message.includes("/private/workflow.yml"),
  );
  for (const result of [
    { exitCode: 0, stdout: "{}", stderr: "" },
    { exitCode: 0, stdout: "not json", stderr: "" },
    { exitCode: 0, stdout: JSON.stringify([{}]), stderr: "" },
  ]) {
    assert.throws(() => assertCleanWorkflowSecurityResult(result));
  }
});
