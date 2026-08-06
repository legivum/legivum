import { spawn } from "node:child_process";
import { mkdtemp, rm, stat } from "node:fs/promises";
import { tmpdir } from "node:os";
import path from "node:path";

export const TRIVY_IMAGE =
  "aquasec/trivy:0.70.0@sha256:be1190afcb28352bfddc4ddeb71470835d16462af68d310f9f4bca710961a41e";
export const MAX_TRIVY_DATABASE_AGE_MS = 24 * 60 * 60 * 1000;

// A workflow that does not parse produces no check at all, so the required
// merge gate silently ceases to exist. That is a property of the merge
// pipeline, not a style concern, which is why the grammar is gated here rather
// than left to review. Pinned by digest like the vulnerability scanner.
export const ACTIONLINT_IMAGE =
  "rhysd/actionlint:1.7.7@sha256:887a259a5a534f3c4f36cb02dca341673c6089431057242cdc931e9f133147e9";

// Regex-based scanning of raw workflow YAML repeatedly proved bypassable — a
// quoted job key, a flow-mapping `permissions: {contents: write}`, and a
// forbidden tool with no trailing whitespace each defeated the line-oriented
// checks in turn, because the whole class of syntax variation is exactly what
// a real parser normalizes away. yq converts a workflow to JSON inside this
// pinned, network-isolated container, and the security policy in
// `workflow.mjs` then runs against the real parsed structure instead of text.
export const YQ_IMAGE =
  "mikefarah/yq:4.53.3@sha256:11a1f0b604b13dbbdc662260d8db6f644b22d8553122a25c1b5b2e8713ca6977";

// Generic GitHub Actions security analysis belongs to a maintained scanner,
// not an ever-growing repository denylist. The immutable identity was verified
// against the v1.29.0 image, whose real CLI supports the offline and strict
// collection flags used by security.mjs.
export const ZIZMOR_IMAGE =
  "ghcr.io/zizmorcore/zizmor:1.29.0@sha256:863026d54f91271b10b60b67ad8054cb37120167e162482597db102b3026a284";

const MAX_CLOCK_SKEW_MS = 5 * 60 * 1000;
const MAX_CAPTURE_BYTES = 1024 * 1024;
const PROJECT_NAME_MAX_LENGTH = 63;

export class DeploymentContractError extends Error {
  constructor(message) {
    super(message);
    this.name = "DeploymentContractError";
  }
}

export class ProcessTimeoutError extends DeploymentContractError {
  constructor(executable, timeoutMs) {
    super(`Process exceeded its ${timeoutMs} ms deadline: ${executable}`);
    this.name = "ProcessTimeoutError";
  }
}

export function validateTrivyDatabaseMetadata(metadata, now = new Date()) {
  if (
    metadata === null ||
    typeof metadata !== "object" ||
    Array.isArray(metadata) ||
    typeof metadata.DownloadedAt !== "string"
  ) {
    throw new DeploymentContractError(
      "Trivy database metadata is missing DownloadedAt.",
    );
  }

  const downloadedAt = new Date(metadata.DownloadedAt);
  if (Number.isNaN(downloadedAt.getTime())) {
    throw new DeploymentContractError(
      "Trivy database DownloadedAt is invalid.",
    );
  }

  const ageMs = now.getTime() - downloadedAt.getTime();
  if (ageMs < -MAX_CLOCK_SKEW_MS) {
    throw new DeploymentContractError(
      "Trivy database DownloadedAt is unreasonably in the future.",
    );
  }
  if (ageMs > MAX_TRIVY_DATABASE_AGE_MS) {
    throw new DeploymentContractError(
      "Trivy vulnerability database is older than 24 hours.",
    );
  }

  return {
    downloadedAt: downloadedAt.toISOString(),
    ageMs: Math.max(0, ageMs),
  };
}

export function createComposeProjectName({ date, processId, entropy }) {
  if (!(date instanceof Date) || Number.isNaN(date.getTime())) {
    throw new DeploymentContractError("A valid project date is required.");
  }
  if (!Number.isSafeInteger(processId) || processId < 0) {
    throw new DeploymentContractError("A non-negative process ID is required.");
  }

  const safeEntropy =
    String(entropy)
      .toLowerCase()
      .replace(/[^a-z0-9]+/g, "-")
      .replace(/^-+|-+$/g, "") || "run";
  const timestamp = date
    .toISOString()
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, "");
  const projectName = `legivum-${timestamp}-p${processId}-${safeEntropy}`;
  return projectName.slice(0, PROJECT_NAME_MAX_LENGTH).replace(/-+$/g, "");
}

export function completeScenarioRun(assertions) {
  if (!Array.isArray(assertions) || assertions.length === 0) {
    throw new DeploymentContractError(
      "A deployment target cannot pass without assertions.",
    );
  }

  const names = new Set();
  for (const assertion of assertions) {
    if (
      assertion === null ||
      typeof assertion !== "object" ||
      typeof assertion.name !== "string" ||
      assertion.name.length === 0 ||
      typeof assertion.passed !== "boolean"
    ) {
      throw new DeploymentContractError(
        "Every deployment assertion requires a name and boolean result.",
      );
    }
    if (names.has(assertion.name)) {
      throw new DeploymentContractError(
        `Duplicate deployment assertion: ${assertion.name}`,
      );
    }
    names.add(assertion.name);
    if (!assertion.passed) {
      throw new DeploymentContractError(
        `Deployment assertion failed: ${assertion.name}`,
      );
    }
  }

  return { assertionCount: assertions.length };
}

export async function withTemporaryDirectory(prefix, action) {
  if (!/^[a-z0-9-]+$/i.test(prefix) || !prefix.endsWith("-")) {
    throw new DeploymentContractError(
      "Temporary directory prefixes must be path-safe and end with a dash.",
    );
  }
  if (typeof action !== "function") {
    throw new DeploymentContractError(
      "Temporary directory work must be a function.",
    );
  }

  const directory = await mkdtemp(path.join(tmpdir(), prefix));
  try {
    return await action(directory);
  } finally {
    await rm(directory, { recursive: true, force: true });
  }
}

export async function assertRequiredRepositoryPaths(
  repositoryRoot,
  relativePaths,
) {
  if (!path.isAbsolute(repositoryRoot)) {
    throw new DeploymentContractError("The repository root must be absolute.");
  }
  if (!Array.isArray(relativePaths) || relativePaths.length === 0) {
    throw new DeploymentContractError(
      "At least one required deployment path must be declared.",
    );
  }

  for (const relativePath of relativePaths) {
    if (
      typeof relativePath !== "string" ||
      relativePath.length === 0 ||
      path.isAbsolute(relativePath) ||
      relativePath.split(/[\\/]/).includes("..")
    ) {
      throw new DeploymentContractError(
        "Required deployment paths must stay repository-relative.",
      );
    }
    try {
      await stat(path.join(repositoryRoot, relativePath));
    } catch (error) {
      if (error.code === "ENOENT") {
        throw new DeploymentContractError(
          `Required deployment path is unavailable: ${relativePath}`,
        );
      }
      throw error;
    }
  }
}

// Builds a stable, sanitized message for a failed Docker/Compose subprocess.
// It never embeds raw stderr/stdout, secret canaries, or absolute paths — only
// the non-secret operation token and the exit code survive so a failure stays
// diagnosable without leaking.
export function summarizeProcessResult(operation, result) {
  const token =
    typeof operation === "string" && /^[a-z0-9-]+$/i.test(operation)
      ? operation
      : "command";
  const exitCode =
    result !== null &&
    typeof result === "object" &&
    Number.isInteger(result.exitCode)
      ? result.exitCode
      : "unknown";
  return `Docker ${token} failed with exit code ${exitCode}.`;
}

// Fails closed on a non-successful Docker/Compose result: a failed listing,
// `compose logs`, or `compose ps` is an error, never silently-empty (clean)
// data. The thrown message is stable and sanitized (no stderr/stdout/path).
export function requireProcessSuccess(result, operation) {
  if (result === null || typeof result !== "object" || result.exitCode !== 0) {
    throw new DeploymentContractError(
      summarizeProcessResult(operation, result),
    );
  }
  return result;
}

// Counts the non-empty lines of a Docker id listing (one resource id per line).
export function countLeftoverLines(raw) {
  if (typeof raw !== "string") {
    return 0;
  }
  return raw
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter((line) => line.length > 0).length;
}

// Fails with a stable, sanitized error when a compose teardown did not fully
// succeed: a non-zero `down` exit or any leftover container/network/volume. The
// message carries only non-secret counts, never names, stderr, or paths.
export function assertCleanTeardown(downExitCode, leftovers) {
  const problems = [];
  if (downExitCode !== 0) {
    problems.push(
      `down exit ${Number.isInteger(downExitCode) ? downExitCode : "unknown"}`,
    );
  }
  const counts =
    leftovers !== null && typeof leftovers === "object" ? leftovers : {};
  for (const type of ["containers", "networks", "volumes"]) {
    const count = Number(counts[type]) || 0;
    if (count > 0) {
      problems.push(`${type}=${count}`);
    }
  }
  if (problems.length > 0) {
    throw new DeploymentContractError(
      `Compose project cleanup did not fully succeed (${problems.join(", ")}).`,
    );
  }
  return true;
}

// Returns a message only from a trusted (already sanitized) DeploymentContractError;
// any other error collapses to a generic phrase so a raw stderr/path/secret in
// its message is never surfaced.
export function safeFailureMessage(error) {
  return error instanceof DeploymentContractError &&
    typeof error.message === "string"
    ? error.message
    : "an unexpected error occurred";
}

// Reports both a primary scenario failure and a cleanup failure in one stable,
// sanitized error so neither is masked by the other.
export function combineFailures(primaryError, cleanupError) {
  return new DeploymentContractError(
    `${safeFailureMessage(primaryError)} Cleanup also failed: ${safeFailureMessage(cleanupError)}`,
  );
}

export function runBoundedProcess(
  executable,
  arguments_,
  { cwd = undefined, env = process.env, timeoutMs } = {},
) {
  if (typeof executable !== "string" || executable.length === 0) {
    throw new DeploymentContractError("A process executable is required.");
  }
  if (
    !Array.isArray(arguments_) ||
    arguments_.some((value) => typeof value !== "string")
  ) {
    throw new DeploymentContractError(
      "Process arguments must be an array of strings.",
    );
  }
  if (!Number.isSafeInteger(timeoutMs) || timeoutMs <= 0) {
    throw new DeploymentContractError(
      "A positive integer process deadline is required.",
    );
  }

  return new Promise((resolve, reject) => {
    let settled = false;
    let capturedBytes = 0;
    const stdout = [];
    const stderr = [];
    const child = spawn(executable, arguments_, {
      cwd,
      env,
      shell: false,
      stdio: ["ignore", "pipe", "pipe"],
    });

    const settleWithError = (error) => {
      if (settled) {
        return;
      }
      settled = true;
      clearTimeout(deadline);
      reject(error);
    };
    const capture = (target) => (chunk) => {
      capturedBytes += chunk.length;
      if (capturedBytes > MAX_CAPTURE_BYTES) {
        child.kill("SIGKILL");
        settleWithError(
          new DeploymentContractError(
            "Child process output exceeded the 1 MiB capture limit.",
          ),
        );
        return;
      }
      target.push(chunk);
    };

    child.stdout.on("data", capture(stdout));
    child.stderr.on("data", capture(stderr));
    child.once("error", (error) => {
      settleWithError(
        error.code === "ENOENT"
          ? new DeploymentContractError(
              `Required executable is unavailable: ${executable}`,
            )
          : new DeploymentContractError("Child process could not start."),
      );
    });
    child.once("exit", (exitCode, signal) => {
      if (settled) {
        return;
      }
      settled = true;
      clearTimeout(deadline);
      resolve({
        exitCode: exitCode ?? 1,
        signal,
        stdout: Buffer.concat(stdout).toString("utf8"),
        stderr: Buffer.concat(stderr).toString("utf8"),
      });
    });

    const deadline = setTimeout(() => {
      child.kill("SIGKILL");
      settleWithError(new ProcessTimeoutError(executable, timeoutMs));
    }, timeoutMs);
  });
}
