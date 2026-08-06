import { randomBytes } from "node:crypto";
import {
  lstat as fsLstat,
  open as fsOpen,
  rename as fsRename,
  rm as fsRm,
  unlink as fsUnlink,
} from "node:fs/promises";
import path from "node:path";

import {
  DeploymentContractError,
  ACTIONLINT_IMAGE,
  TRIVY_IMAGE,
  YQ_IMAGE,
  ZIZMOR_IMAGE,
  safeFailureMessage,
} from "./contract.mjs";

// Pure contract for the production Trivy security runner. Every function here is
// deterministic and I/O-free so the orchestration in `security-scan.mjs` stays a
// thin, testable shell: it builds the exact mandated Trivy invocations, wraps
// them in a digest-pinned scanner container that never receives the Docker
// socket, and parses the resulting JSON under strict size and structural bounds.

// In-container mount targets. These are fixed by the mandated Trivy invocations
// and must match `createScannerRunArguments` and the argument builders below.
export const SCAN_CACHE_MOUNT = "/scan/cache";
export const SCAN_OUTPUT_MOUNT = "/scan/output";
export const SCAN_WORKSPACE_MOUNT = "/workspace";
export const SCAN_IMAGE_TAR_MOUNT = "/scan/image/legivum.tar";
export const SCAN_CANARY_MOUNT = "/scan/canary";

// Every scan carries the mandated 10-minute Trivy timeout; the outer subprocess
// deadline in the orchestrator adds headroom on top of it.
export const SCAN_TIMEOUT = "10m";

export const REPOSITORY_REPORT_NAME = "repository.json";
export const IMAGE_FIXED_REPORT_NAME = "image-fixed.json";
export const IMAGE_ALL_REPORT_NAME = "image-all.json";
export const CANARY_REPORT_NAME = "canary.json";
// The database metadata file is copied out of the cache into a runner-owned
// artifact and validated with our own parser rather than trusting Trivy's exit.
export const DATABASE_METADATA_ARTIFACT = "trivy-db-metadata.json";

// Reports are bounded so a hostile or runaway scanner output can never exhaust
// memory. HIGH/CRITICAL-only JSON is small; 32 MiB is generous headroom. The
// metadata file is a few hundred bytes, bounded well under 64 KiB.
export const MAX_REPORT_BYTES = 32 * 1024 * 1024;
export const MAX_METADATA_BYTES = 64 * 1024;

// The scanner image is pinned to this exact Trivy version; every report must
// carry it so a swapped or mismatched scanner cannot pass unnoticed.
export const TRIVY_VERSION = "0.70.0";

// A single, explicit, official vulnerability-DB source. Trivy's default is a
// fallback chain across several registries, so it does not prove which registry
// served the DB. Pinning one source makes the download deterministic and lets
// the published evidence record exactly where the DB came from. The download
// argument and the recorded evidence source are this same constant.
export const TRIVY_DB_REPOSITORY = "ghcr.io/aquasecurity/trivy-db:2";

const CONTAINER_NAME_PATTERN = /^[a-z0-9][a-z0-9_.-]{0,127}$/i;
const USER_PATTERN = /^\d+:\d+$/;
const SEVERITIES = "HIGH,CRITICAL";
const SHA256_PATTERN = /^[0-9a-f]{64}$/;
const WORKFLOW_FILE_PATTERN =
  /^\.github\/workflows\/[A-Za-z0-9][A-Za-z0-9._-]{0,127}\.ya?ml$/;
const OPERATION_TOKEN_PATTERN = /^[a-z0-9-]+$/i;
const ISO_TIMESTAMP = /^\d{4}-\d{2}-\d{2}T/;
const SECURITY_ARTIFACT_PATTERN =
  /^artifacts\/security\/[a-z0-9][a-z0-9._-]{0,127}$/i;

function outputPath(name) {
  return `${SCAN_OUTPUT_MOUNT}/${name}`;
}

// Downloads a fresh vulnerability database into the shared cache before any
// scan runs, so the age assertion measures a genuine refresh.
export function createDatabaseDownloadArguments() {
  return [
    "image",
    "--cache-dir",
    SCAN_CACHE_MOUNT,
    "--download-db-only",
    "--db-repository",
    TRIVY_DB_REPOSITORY,
    "--timeout",
    SCAN_TIMEOUT,
  ];
}

// Repository secret + misconfiguration scan over the read-only workspace mount.
export function createRepositoryScanArguments() {
  return [
    "fs",
    "--cache-dir",
    SCAN_CACHE_MOUNT,
    "--timeout",
    SCAN_TIMEOUT,
    "--scanners",
    "secret,misconfig",
    "--severity",
    SEVERITIES,
    "--exit-code",
    "1",
    "--format",
    "json",
    "--output",
    outputPath(REPOSITORY_REPORT_NAME),
    SCAN_WORKSPACE_MOUNT,
  ];
}

// Fixed HIGH/CRITICAL image vulnerabilities: these gate the build.
export function createImageFixedScanArguments() {
  return [
    "image",
    "--cache-dir",
    SCAN_CACHE_MOUNT,
    "--timeout",
    SCAN_TIMEOUT,
    "--input",
    SCAN_IMAGE_TAR_MOUNT,
    "--scanners",
    "vuln",
    "--severity",
    SEVERITIES,
    "--ignore-unfixed",
    "--exit-code",
    "1",
    "--format",
    "json",
    "--output",
    outputPath(IMAGE_FIXED_REPORT_NAME),
  ];
}

// All HIGH/CRITICAL image vulnerabilities, including unfixed. Never fails on its
// own (`--exit-code 0`); the unfixed remainder is recorded, not a gate.
export function createImageAllScanArguments() {
  return [
    "image",
    "--cache-dir",
    SCAN_CACHE_MOUNT,
    "--timeout",
    SCAN_TIMEOUT,
    "--input",
    SCAN_IMAGE_TAR_MOUNT,
    "--scanners",
    "vuln",
    "--severity",
    SEVERITIES,
    "--exit-code",
    "0",
    "--format",
    "json",
    "--output",
    outputPath(IMAGE_ALL_REPORT_NAME),
  ];
}

// A negative control: the secret scanner runs over an isolated mount that holds
// a single ephemeral canary secret. A run that reports no secret proves the
// scanner is not actually detecting, and must fail the gate.
export function createCanaryScanArguments() {
  return [
    "fs",
    "--cache-dir",
    SCAN_CACHE_MOUNT,
    "--timeout",
    SCAN_TIMEOUT,
    "--scanners",
    "secret",
    "--exit-code",
    "0",
    "--format",
    "json",
    "--output",
    outputPath(CANARY_REPORT_NAME),
    SCAN_CANARY_MOUNT,
  ];
}

// Wraps a Trivy invocation in the digest-pinned scanner container. The cache and
// output directories are writable host mounts; every input (workspace, image
// tar, canary) is mounted read-only. The Docker socket is never mounted, so the
// scanner cannot reach the daemon. Arguments are literal (the runner uses
// `shell: false`), and the container name is unique per invocation.
// Lints every workflow for grammar. The workspace is mounted read-only and the
// container gets no network and no Docker socket: actionlint only needs to read
// files. The caller supplies the host uid:gid, because the workspace lives under
// a 0700 mkdtemp directory that no other user can traverse. shellcheck/pyflakes
// are disabled because they are not installed in this image and their absence
// would otherwise be reported as a finding. Files are passed explicitly rather
// than relying on actionlint's project auto-discovery, which walks up looking
// for a Git repository and exits 3 when it finds none: the effective workspace
// is a materialized copy and deliberately carries no .git.
export function createWorkflowLintArguments({
  containerName,
  workspaceDir,
  user,
  workflowFiles,
}) {
  if (
    typeof containerName !== "string" ||
    !CONTAINER_NAME_PATTERN.test(containerName)
  ) {
    throw new DeploymentContractError(
      "A safe, unique workflow linter container name is required.",
    );
  }
  if (typeof workspaceDir !== "string" || !path.isAbsolute(workspaceDir)) {
    throw new DeploymentContractError(
      "The workflow linter workspace must be an absolute path.",
    );
  }
  if (
    !Array.isArray(workflowFiles) ||
    workflowFiles.length === 0 ||
    workflowFiles.some((file) => !WORKFLOW_FILE_PATTERN.test(file))
  ) {
    throw new DeploymentContractError(
      "The workflow linter requires explicit repository-relative workflow files.",
    );
  }

  const args = ["run", "--rm", "--name", containerName];
  if (user !== undefined) {
    if (typeof user !== "string" || !USER_PATTERN.test(user)) {
      throw new DeploymentContractError(
        "The workflow linter user must be a numeric uid:gid.",
      );
    }
    args.push("--user", user);
  }
  args.push(
    "--network",
    "none",
    "--read-only",
    "--volume",
    `${workspaceDir}:/repo:ro`,
    "--workdir",
    "/repo",
    ACTIONLINT_IMAGE,
    "-shellcheck=",
    "-pyflakes=",
    "-no-color",
    ...workflowFiles,
  );
  return args;
}

// Converts one workflow file to JSON via a real, sandboxed YAML parser: no
// network, no writable root, no Docker socket, a non-root user, and a
// read-only workspace mount, since the tool only needs to read one file.
// Output goes to stdout, which the caller captures and parses.
export function createWorkflowJsonArguments({
  containerName,
  workspaceDir,
  workflowFile,
  user,
}) {
  if (
    typeof containerName !== "string" ||
    !CONTAINER_NAME_PATTERN.test(containerName)
  ) {
    throw new DeploymentContractError(
      "A safe, unique workflow parser container name is required.",
    );
  }
  if (typeof workspaceDir !== "string" || !path.isAbsolute(workspaceDir)) {
    throw new DeploymentContractError(
      "The workflow parser workspace must be an absolute path.",
    );
  }
  if (
    typeof workflowFile !== "string" ||
    !WORKFLOW_FILE_PATTERN.test(workflowFile)
  ) {
    throw new DeploymentContractError(
      "The workflow parser requires one explicit repository-relative workflow file.",
    );
  }

  const args = ["run", "--rm", "--name", containerName];
  if (user !== undefined) {
    if (typeof user !== "string" || !USER_PATTERN.test(user)) {
      throw new DeploymentContractError(
        "The workflow parser user must be a numeric uid:gid.",
      );
    }
    args.push("--user", user);
  }
  args.push(
    "--network",
    "none",
    "--read-only",
    "--volume",
    `${workspaceDir}:/repo:ro`,
    "--workdir",
    "/repo",
    YQ_IMAGE,
    "-o=json",
    "eval",
    ".",
    workflowFile,
  );
  return args;
}

// Runs the official GitHub Actions security scanner over the explicitly
// enumerated workflow set. Collection is strict, configuration and inline
// ignores are disabled, and offline is enforced both by the CLI and Docker's
// network namespace. The workspace is read-only and the container receives no
// capabilities or Docker socket.
export function createWorkflowSecurityArguments({
  containerName,
  workspaceDir,
  user,
  workflowFiles,
}) {
  if (
    typeof containerName !== "string" ||
    !CONTAINER_NAME_PATTERN.test(containerName)
  ) {
    throw new DeploymentContractError(
      "A safe, unique workflow security container name is required.",
    );
  }
  if (typeof workspaceDir !== "string" || !path.isAbsolute(workspaceDir)) {
    throw new DeploymentContractError(
      "The workflow security workspace must be an absolute path.",
    );
  }
  if (
    !Array.isArray(workflowFiles) ||
    workflowFiles.length === 0 ||
    workflowFiles.some((file) => !WORKFLOW_FILE_PATTERN.test(file))
  ) {
    throw new DeploymentContractError(
      "Workflow security analysis requires explicit repository-relative workflow files.",
    );
  }

  const args = [
    "run",
    "--rm",
    "--name",
    containerName,
    "--network",
    "none",
    "--read-only",
    "--security-opt",
    "no-new-privileges",
    "--cap-drop",
    "ALL",
  ];
  if (user !== undefined) {
    if (typeof user !== "string" || !USER_PATTERN.test(user)) {
      throw new DeploymentContractError(
        "The workflow security user must be a numeric uid:gid.",
      );
    }
    args.push("--user", user);
  }
  args.push(
    "--volume",
    `${workspaceDir}:/repo:ro`,
    "--workdir",
    "/repo",
    ZIZMOR_IMAGE,
    "--offline",
    "--strict-collection",
    "--collect",
    "workflows",
    "--no-config",
    "--no-ignores",
    "--format",
    "json",
    "--no-progress",
    "--color",
    "never",
    ...workflowFiles,
  );
  return args;
}

export function assertCleanWorkflowSecurityResult(result) {
  if (
    result === null ||
    typeof result !== "object" ||
    !Number.isInteger(result.exitCode) ||
    typeof result.stdout !== "string"
  ) {
    throw new DeploymentContractError(
      "GitHub Actions security analysis returned an invalid result.",
    );
  }
  if (Buffer.byteLength(result.stdout, "utf8") > 4 * 1024 * 1024) {
    throw new DeploymentContractError(
      "GitHub Actions security analysis output exceeded its size bound.",
    );
  }
  let findings;
  try {
    findings = JSON.parse(result.stdout);
  } catch {
    throw new DeploymentContractError(
      "GitHub Actions security analysis returned unreadable output.",
    );
  }
  if (!Array.isArray(findings)) {
    throw new DeploymentContractError(
      "GitHub Actions security analysis returned an invalid report.",
    );
  }
  if (result.exitCode !== 0 || findings.length > 0) {
    // Finding content can carry repository paths or attacker-controlled YAML.
    // Keep it out of terminal errors and verification artifacts.
    throw new DeploymentContractError(
      "GitHub Actions security analysis found policy violations.",
    );
  }
  return true;
}

export function createScannerRunArguments({
  containerName,
  cacheDir,
  outputDir,
  readOnlyMounts = [],
  user,
  trivyArguments,
}) {
  if (
    typeof containerName !== "string" ||
    !CONTAINER_NAME_PATTERN.test(containerName)
  ) {
    throw new DeploymentContractError(
      "A safe, unique scanner container name is required.",
    );
  }
  if (!path.isAbsolute(cacheDir) || !path.isAbsolute(outputDir)) {
    throw new DeploymentContractError(
      "Scanner cache and output directories must be absolute.",
    );
  }
  if (
    !Array.isArray(trivyArguments) ||
    trivyArguments.length === 0 ||
    trivyArguments.some((value) => typeof value !== "string")
  ) {
    throw new DeploymentContractError(
      "Scanner requires a non-empty array of literal Trivy arguments.",
    );
  }
  if (!Array.isArray(readOnlyMounts)) {
    throw new DeploymentContractError("Read-only mounts must be an array.");
  }

  const args = ["run", "--rm", "--name", containerName];
  if (user !== undefined) {
    if (typeof user !== "string" || !USER_PATTERN.test(user)) {
      throw new DeploymentContractError(
        "The scanner user must be a numeric uid:gid.",
      );
    }
    args.push("--user", user);
  }
  args.push("--volume", `${cacheDir}:${SCAN_CACHE_MOUNT}`);
  args.push("--volume", `${outputDir}:${SCAN_OUTPUT_MOUNT}`);
  for (const mount of readOnlyMounts) {
    if (
      mount === null ||
      typeof mount !== "object" ||
      typeof mount.hostPath !== "string" ||
      !path.isAbsolute(mount.hostPath) ||
      typeof mount.containerPath !== "string" ||
      !mount.containerPath.startsWith("/")
    ) {
      throw new DeploymentContractError(
        "Every read-only mount needs an absolute host path and container path.",
      );
    }
    args.push("--volume", `${mount.hostPath}:${mount.containerPath}:ro`);
  }
  args.push(TRIVY_IMAGE, ...trivyArguments);
  return args;
}

// Parses a Trivy JSON report under strict size and structural bounds, returning
// a normalized shape whose finding arrays are guaranteed present. A recognizable
// Trivy 0.70.0 envelope (`SchemaVersion` plus `Trivy.Version`) is required, so an
// empty `{}`, a wrong version, or a truncated report can never be read as clean.
// A clean 0.70.0 report omits `Results` entirely, which stays valid. The thrown
// messages are stable and carry no raw report content or paths.
export function parseTrivyReport(raw, { maxBytes = MAX_REPORT_BYTES } = {}) {
  if (typeof raw !== "string") {
    throw new DeploymentContractError("A Trivy report string is required.");
  }
  if (Buffer.byteLength(raw, "utf8") > maxBytes) {
    throw new DeploymentContractError(
      "The Trivy report exceeds its size bound.",
    );
  }
  let parsed;
  try {
    parsed = JSON.parse(raw);
  } catch {
    throw new DeploymentContractError("The Trivy report is not valid JSON.");
  }
  if (parsed === null || typeof parsed !== "object" || Array.isArray(parsed)) {
    throw new DeploymentContractError("The Trivy report is not a JSON object.");
  }
  if (typeof parsed.SchemaVersion !== "number") {
    throw new DeploymentContractError(
      "The Trivy report is missing its schema envelope.",
    );
  }
  if (
    parsed.Trivy === null ||
    typeof parsed.Trivy !== "object" ||
    parsed.Trivy.Version !== TRIVY_VERSION
  ) {
    throw new DeploymentContractError(
      "The Trivy report was not produced by the pinned scanner version.",
    );
  }
  const results = parsed.Results;
  if (results !== undefined && !Array.isArray(results)) {
    throw new DeploymentContractError(
      "The Trivy report has a malformed Results field.",
    );
  }
  const normalized = (results ?? []).map((result) => {
    if (
      result === null ||
      typeof result !== "object" ||
      Array.isArray(result)
    ) {
      throw new DeploymentContractError("A Trivy result entry is malformed.");
    }
    return {
      vulnerabilities: requireFindingArray(result.Vulnerabilities),
      secrets: requireFindingArray(result.Secrets),
      misconfigurations: requireFindingArray(result.Misconfigurations),
    };
  });
  return { results: normalized };
}

function requireFindingArray(value) {
  if (value === undefined) {
    return [];
  }
  if (!Array.isArray(value)) {
    throw new DeploymentContractError(
      "A Trivy finding collection is malformed.",
    );
  }
  return value;
}

export function countRepositoryFindings(report) {
  let secrets = 0;
  let misconfigurations = 0;
  for (const result of report.results) {
    secrets += result.secrets.length;
    misconfigurations += result.misconfigurations.length;
  }
  return { secrets, misconfigurations };
}

export function countHighCriticalVulnerabilities(report) {
  let count = 0;
  for (const result of report.results) {
    for (const vulnerability of result.vulnerabilities) {
      const severity = String(vulnerability?.Severity ?? "").toUpperCase();
      if (severity === "HIGH" || severity === "CRITICAL") {
        count += 1;
      }
    }
  }
  return count;
}

export function reportHasSecretFinding(report) {
  return report.results.some((result) => result.secrets.length > 0);
}

// Turns the parsed reports into the gate assertions plus a sanitized numeric
// summary. Fixed HIGH/CRITICAL vulnerabilities and any repository secret or
// misconfiguration fail; unfixed vulnerabilities are recorded but never gate on
// their own.
export function evaluateSecurityFindings({ repository, imageFixed, imageAll }) {
  const repositoryFindings = countRepositoryFindings(repository);
  const imageFixedHighCritical = countHighCriticalVulnerabilities(imageFixed);
  const imageAllHighCritical = countHighCriticalVulnerabilities(imageAll);
  const imageUnfixedHighCritical = Math.max(
    0,
    imageAllHighCritical - imageFixedHighCritical,
  );

  const assertions = [
    {
      name: "repository-has-no-high-or-critical-secrets",
      passed: repositoryFindings.secrets === 0,
    },
    {
      name: "repository-has-no-high-or-critical-misconfigurations",
      passed: repositoryFindings.misconfigurations === 0,
    },
    {
      name: "image-has-no-fixed-high-or-critical-vulnerabilities",
      passed: imageFixedHighCritical === 0,
    },
  ];

  const summary = {
    repositorySecrets: repositoryFindings.secrets,
    repositoryMisconfigurations: repositoryFindings.misconfigurations,
    imageFixedHighCritical,
    imageAllHighCritical,
    imageUnfixedHighCritical,
  };

  return { assertions, summary };
}

// Parses the copied database metadata under a strict size bound before the age
// assertion (in `contract.mjs`) runs against it.
export function parseTrivyDatabaseMetadata(
  raw,
  { maxBytes = MAX_METADATA_BYTES } = {},
) {
  if (typeof raw !== "string") {
    throw new DeploymentContractError(
      "A Trivy database metadata string is required.",
    );
  }
  if (Buffer.byteLength(raw, "utf8") > maxBytes) {
    throw new DeploymentContractError(
      "The Trivy database metadata exceeds its size bound.",
    );
  }
  try {
    return JSON.parse(raw);
  } catch {
    throw new DeploymentContractError(
      "The Trivy database metadata is not valid JSON.",
    );
  }
}

// Correlates a scanner's exit code with the outcome it must report. Trivy uses
// its `--exit-code` value only when it finds gating matches, so for the gating
// scans a clean report must exit 0 and a report with findings must exit 1;
// `image-all`, `canary`, and the DB download must exit exactly 0. Any other
// combination is a tooling failure that must never be read as a clean pass. The
// message carries only the safe role token and the numeric exit code.
export function assertScanExit(role, exitCode, expectedExitCode) {
  const token = OPERATION_TOKEN_PATTERN.test(String(role)) ? role : "scan";
  if (!Number.isInteger(exitCode)) {
    throw new DeploymentContractError(
      `The ${token} scan did not report an exit code.`,
    );
  }
  if (exitCode !== expectedExitCode) {
    throw new DeploymentContractError(
      `The ${token} scan exit ${exitCode} did not match its findings.`,
    );
  }
  return true;
}

// Splits a NUL-separated `git ... -z` listing into entries, dropping the
// trailing empty produced by the terminating NUL.
export function parseNulSeparated(raw) {
  if (typeof raw !== "string") {
    throw new DeploymentContractError("A git listing string is required.");
  }
  return raw.split("\0").filter((entry) => entry.length > 0);
}

// Computes the deterministic effective workspace: every Git-tracked file still
// present in the worktree (deletions honored) unioned with every non-ignored
// untracked file (modifications reflected because the caller copies current
// content). Ignored/generated/local data never appears because it is in neither
// git list. Paths that escape the workspace are rejected so a hostile entry
// cannot be copied outside the isolated tree.
export function computeEffectiveWorkspaceFiles({
  tracked,
  deleted,
  untracked,
}) {
  for (const [name, list] of [
    ["tracked", tracked],
    ["deleted", deleted],
    ["untracked", untracked],
  ]) {
    if (
      !Array.isArray(list) ||
      list.some((value) => typeof value !== "string")
    ) {
      throw new DeploymentContractError(
        `The ${name} file list must be an array of strings.`,
      );
    }
  }

  const deletedSet = new Set(deleted);
  const effective = new Set();
  for (const relativePath of tracked) {
    if (!deletedSet.has(relativePath)) {
      effective.add(relativePath);
    }
  }
  for (const relativePath of untracked) {
    effective.add(relativePath);
  }

  const files = [...effective];
  for (const relativePath of files) {
    if (
      relativePath.length === 0 ||
      path.isAbsolute(relativePath) ||
      relativePath.split(/[\\/]/).includes("..")
    ) {
      throw new DeploymentContractError(
        "An effective workspace path escaped the repository.",
      );
    }
  }
  return files.sort();
}

// Stable, sanitized message for a failed non-Docker preparation step (git
// archive/list, tar extract). Only the safe operation token and exit code
// survive; stderr/stdout, paths, and secrets never do.
export function summarizeStepFailure(operation, result) {
  const token = OPERATION_TOKEN_PATTERN.test(String(operation))
    ? operation
    : "preparation";
  const exitCode =
    result !== null &&
    typeof result === "object" &&
    Number.isInteger(result.exitCode)
      ? result.exitCode
      : "unknown";
  return `The ${token} step failed with exit code ${exitCode}.`;
}

// Fails closed on a non-zero preparation step: a failed git/tar invocation is an
// error, never an inferred-empty (and therefore vacuously clean) workspace.
export function requireStepSuccess(result, operation) {
  if (result === null || typeof result !== "object" || result.exitCode !== 0) {
    throw new DeploymentContractError(summarizeStepFailure(operation, result));
  }
  return result;
}

// Assembles the persisted, sanitized database evidence. Every field is validated
// so the published artifact cannot silently omit the scanner identity, DB
// source, content digest, download time, or scan window.
export function buildDatabaseEvidence({
  scannerImage,
  databaseSource,
  databaseSha256,
  downloadedAt,
  databaseAgeMs,
  scanStartedAt,
  scanCompletedAt,
}) {
  if (typeof scannerImage !== "string" || scannerImage.length === 0) {
    throw new DeploymentContractError("The scanner identity is required.");
  }
  if (typeof databaseSource !== "string" || databaseSource.length === 0) {
    throw new DeploymentContractError("The database source is required.");
  }
  if (
    typeof databaseSha256 !== "string" ||
    !SHA256_PATTERN.test(databaseSha256)
  ) {
    throw new DeploymentContractError(
      "The database content digest must be a SHA-256 hex string.",
    );
  }
  for (const [name, value] of [
    ["downloadedAt", downloadedAt],
    ["scanStartedAt", scanStartedAt],
    ["scanCompletedAt", scanCompletedAt],
  ]) {
    if (typeof value !== "string" || !ISO_TIMESTAMP.test(value)) {
      throw new DeploymentContractError(
        `A valid ${name} timestamp is required.`,
      );
    }
  }
  if (!Number.isInteger(databaseAgeMs) || databaseAgeMs < 0) {
    throw new DeploymentContractError(
      "The database age must be a non-negative integer.",
    );
  }
  return Object.freeze({
    scanner: scannerImage,
    databaseSource,
    databaseSha256,
    downloadedAt,
    databaseAgeMs,
    scanStartedAt,
    scanCompletedAt,
  });
}

// Classifies a workspace entry, failing closed on anything that is not a plain
// file or a symlink (an unsupported special node, submodule/gitlink, or stray
// directory entry). The message is sanitized and carries no path.
export function assertSupportedWorkspaceEntry(info) {
  if (info !== null && typeof info === "object") {
    if (typeof info.isSymbolicLink === "function" && info.isSymbolicLink()) {
      return "symlink";
    }
    if (typeof info.isFile === "function" && info.isFile()) {
      return "file";
    }
  }
  throw new DeploymentContractError(
    "An unsupported workspace entry was encountered.",
  );
}

// Folds a list of failures into one stable, sanitized error, dropping empties
// and passing every message through `safeFailureMessage` so a raw stderr, path,
// or secret in an untrusted error can never leak. Returns null when nothing
// failed.
export function aggregateSanitizedFailures(errors) {
  const messages = (Array.isArray(errors) ? errors : [])
    .filter((error) => error !== null && error !== undefined)
    .map((error) => safeFailureMessage(error));
  if (messages.length === 0) {
    return null;
  }
  return new DeploymentContractError(messages.join(" "));
}

// Wraps a sanitized summary as pre-final staging evidence. Staged content is
// explicitly NOT passed, so a staging directory left behind by a discard failure
// can never be mistaken for a passed artifact.
export function stagedSummary(summary) {
  return { ...summary, status: "staged" };
}

// The final, immutable summary. Only finalization — after every required
// cleanup has succeeded — publishes a passed summary.
export function passedSummary(summary) {
  return { ...summary, status: "passed" };
}

// Artifact identifiers are printed to the terminal and resolved below the
// repository root. Accept one canonical, platform-independent shape so an
// injected absolute path, alternate separator, traversal segment, or control
// character can never escape into either operation.
export function validateSecurityArtifactIdentifier(identifier) {
  if (
    typeof identifier !== "string" ||
    !SECURITY_ARTIFACT_PATTERN.test(identifier)
  ) {
    throw new DeploymentContractError(
      "The security evidence artifact identifier is invalid.",
    );
  }
  return identifier;
}

// Selects only paths this run actually owns. Merely computing an intended final
// or candidate path does not grant deletion authority: a collision may belong
// to an earlier run and must be preserved.
export function selectUnpublishedEvidencePaths({
  stagingDir,
  finalDir,
  ownsFinal,
  candidatePath,
  ownsCandidate,
}) {
  return [
    stagingDir,
    ownsFinal ? finalDir : null,
    ownsCandidate ? candidatePath : null,
  ].filter(Boolean);
}

// Prepares the passed summary outside the public `artifacts/security` namespace
// but on the same filesystem, then reveals the directory while it still claims
// "staged". The final operation atomically replaces the staged summary with the
// prepared passed summary. Therefore a failed swap can leave only staged content
// at the final artifact path. Every rollback/temporary-file failure is surfaced.
// Operations and the candidate path are injectable for fault-injection tests.
export async function finalizeStagedEvidence({
  stagingDir,
  finalDir,
  summary,
  passedSummaryPath = path.join(
    path.dirname(path.dirname(finalDir)),
    `.security-summary-${randomBytes(12).toString("hex")}.tmp`,
  ),
  lstat = fsLstat,
  open = fsOpen,
  rename = fsRename,
  rm = fsRm,
  unlink = fsUnlink,
  onCandidateOwned = () => {},
  onFinalOwned = () => {},
  onCandidateConsumed = () => {},
}) {
  const summaryPath = path.join(finalDir, "summary.json");
  try {
    await lstat(finalDir);
    throw new DeploymentContractError(
      "The security evidence artifact already exists.",
    );
  } catch (error) {
    if (error instanceof DeploymentContractError) {
      throw error;
    }
    if (error?.code !== "ENOENT") {
      throw new DeploymentContractError(
        "The security evidence artifact availability could not be verified.",
      );
    }
  }

  let candidateHandle = null;
  let candidateOwned = false;
  try {
    candidateHandle = await open(passedSummaryPath, "wx", 0o600);
    candidateOwned = true;
    onCandidateOwned();
    await candidateHandle.writeFile(
      `${JSON.stringify(passedSummary(summary), null, 2)}\n`,
      "utf8",
    );
    await candidateHandle.close();
    candidateHandle = null;
  } catch (error) {
    const cleanupFailures = [];
    if (candidateHandle !== null) {
      try {
        await candidateHandle.close();
      } catch (cleanupFailure) {
        cleanupFailures.push(cleanupFailure);
      }
    }
    if (candidateOwned) {
      try {
        await unlink(passedSummaryPath);
      } catch (cleanupFailure) {
        if (cleanupFailure?.code !== "ENOENT") {
          cleanupFailures.push(cleanupFailure);
        }
      }
    }
    throw aggregateSanitizedFailures([error, ...cleanupFailures]);
  }

  let finalOwned = false;
  try {
    await rename(stagingDir, finalDir);
    finalOwned = true;
    onFinalOwned();
  } catch (error) {
    const cleanupFailures = [];
    if (finalOwned) {
      try {
        await rm(finalDir, { recursive: true, force: true });
      } catch (cleanupFailure) {
        cleanupFailures.push(cleanupFailure);
      }
    }
    try {
      await unlink(passedSummaryPath);
    } catch (cleanupFailure) {
      if (cleanupFailure?.code !== "ENOENT") {
        cleanupFailures.push(cleanupFailure);
      }
    }
    throw aggregateSanitizedFailures([error, ...cleanupFailures]);
  }

  try {
    await rename(passedSummaryPath, summaryPath);
    onCandidateConsumed();
  } catch (error) {
    const rollbackFailures = [];
    try {
      await rm(finalDir, { recursive: true, force: true });
    } catch (rollbackFailure) {
      rollbackFailures.push(rollbackFailure);
    }
    try {
      await unlink(passedSummaryPath);
    } catch (cleanupFailure) {
      if (cleanupFailure?.code !== "ENOENT") {
        rollbackFailures.push(cleanupFailure);
      }
    }
    throw aggregateSanitizedFailures([error, ...rollbackFailures]);
  }
}

// Two-phase, fail-closed coordinator. The scan may stage safe (non-passed)
// evidence, but the final passed artifact becomes visible ONLY after every
// required cleanup succeeds and the staged evidence is finalized. A resolved
// scan MUST have staged evidence, and its intended identifier is validated
// before finalization performs any side effect. On any primary, cleanup,
// finalize, missing-staging, or staging-discard failure, every remaining cleanup
// is still attempted independently, the unpublished evidence is discarded, and
// the sanitized failures are aggregated. All steps are injected so the ordering
// is testable without Docker.
export async function coordinateSecurityRun({
  scanToStaging,
  cleanup,
  getArtifactIdentifier,
  finalize,
  discardStaging,
  hasStaging,
}) {
  let primaryError = null;
  let summary = null;
  try {
    summary = await scanToStaging();
  } catch (error) {
    primaryError = error;
  }

  const failures = [];
  try {
    await cleanup();
  } catch (error) {
    failures.push(error);
  }

  let artifact = null;
  if (!primaryError && failures.length === 0) {
    if (!hasStaging()) {
      // A scan that resolved without staging evidence must never be reported as
      // a pass.
      failures.push(
        new DeploymentContractError(
          "The security scan resolved without staged evidence.",
        ),
      );
    } else {
      let intendedArtifact = null;
      try {
        intendedArtifact = validateSecurityArtifactIdentifier(
          getArtifactIdentifier(),
        );
      } catch (error) {
        failures.push(error);
      }
      if (intendedArtifact !== null) {
        try {
          await finalize(intendedArtifact);
          artifact = intendedArtifact;
        } catch (error) {
          failures.push(error);
        }
      }
    }
  }

  // Discard any staged-but-not-finalized evidence; a discard failure is
  // surfaced, never swallowed.
  if (artifact === null && hasStaging()) {
    try {
      await discardStaging();
    } catch (error) {
      failures.push(error);
    }
  }

  const aggregate = aggregateSanitizedFailures([primaryError, ...failures]);
  if (aggregate) {
    throw aggregate;
  }
  return { artifact, summary };
}
