import { spawn } from "node:child_process";
import { mkdtemp, rm, stat } from "node:fs/promises";
import { tmpdir } from "node:os";
import path from "node:path";

export const TRIVY_IMAGE =
  "aquasec/trivy:0.70.0@sha256:be1190afcb28352bfddc4ddeb71470835d16462af68d310f9f4bca710961a41e";
export const MAX_TRIVY_DATABASE_AGE_MS = 24 * 60 * 60 * 1000;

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
