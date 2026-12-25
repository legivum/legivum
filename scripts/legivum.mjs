import { spawn } from "node:child_process";
import {
  appendFile,
  mkdir,
  readFile,
  readdir,
  writeFile,
} from "node:fs/promises";
import path from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

import { affectsServer, readPullRequestDiff } from "./ci-scope.mjs";

export const COMMANDS = Object.freeze([
  "bootstrap",
  "format",
  "format-check",
  "lint",
  "typecheck",
  "test-fast",
  "test-integration",
  "test-architecture",
  "test-contract",
  "test-e2e",
  "test-migration",
  "test-security",
  "test-deployment",
  "test-performance-smoke",
  "test-recovery",
  "build-production",
  "ci-scope",
  "verify",
  "verify-work-item",
]);

// Commands a verification manifest may require. `format` rewrites the working
// tree, `ci-scope` checks nothing and `verify`/`verify-work-item` would recurse,
// so they stay out.
// `bootstrap` is included deliberately: it owns the toolchain pin checks, and
// leaving it outside this set is why a broken pin could pass every gate.
const VERIFICATION_COMMANDS = new Set(
  COMMANDS.filter(
    (command) =>
      !["format", "ci-scope", "verify", "verify-work-item"].includes(command),
  ),
);

const ALLOWED_MANIFEST_KEYS = new Set([
  "schemaVersion",
  "workItemId",
  "requiredCommands",
  "allowSkippedCommands",
]);

export const EXIT_CODES = Object.freeze({
  success: 0,
  verification: 1,
  usage: 2,
  tooling: 3,
});

const STATUS_VALUES = new Set(["passed", "failed", "skipped"]);
const E2E_SHARD_PATTERN = /^([1-9])\/([1-9])$/;
const WORK_ITEM_PATTERN = /^[A-Z][A-Z0-9-]{2,63}$/;
const scriptDirectory = path.dirname(fileURLToPath(import.meta.url));
const repositoryRoot = path.resolve(scriptDirectory, "..");
let runSequence = 0;

export class ContractError extends Error {
  constructor(message, exitCode = EXIT_CODES.usage) {
    super(message);
    this.name = "ContractError";
    this.exitCode = exitCode;
  }
}

export function isValidWorkItemId(value) {
  return typeof value === "string" && WORK_ITEM_PATTERN.test(value);
}

export function isValidShard(value) {
  const match = E2E_SHARD_PATTERN.exec(value);
  return match !== null && Number(match[1]) <= Number(match[2]);
}

export function parseCliArguments(arguments_) {
  if (!Array.isArray(arguments_) || arguments_.length === 0) {
    throw new ContractError(
      `A command is required. Available commands: ${COMMANDS.join(", ")}`,
    );
  }

  const [command, ...rest] = arguments_;
  if (!COMMANDS.includes(command)) {
    throw new ContractError(`Unknown command: ${command}`);
  }

  if (command === "verify-work-item") {
    if (rest.length !== 1 || !isValidWorkItemId(rest[0])) {
      throw new ContractError(
        "verify-work-item requires one safe work-item ID.",
      );
    }

    return { command, workItemId: rest[0] };
  }

  if (command === "test-e2e" && rest.length > 0) {
    if (rest.length !== 1 || !isValidShard(rest[0])) {
      throw new ContractError(
        "test-e2e accepts one optional shard such as 1/2.",
      );
    }

    return { command, workItemId: null, shard: rest[0] };
  }

  if (rest.length !== 0) {
    throw new ContractError(`${command} does not accept arguments.`);
  }

  return { command, workItemId: null };
}

function assertStringArray(value, fieldName) {
  if (
    !Array.isArray(value) ||
    value.some((item) => typeof item !== "string")
  ) {
    throw new ContractError(`${fieldName} must be an array of strings.`);
  }

  if (new Set(value).size !== value.length) {
    throw new ContractError(`${fieldName} must not contain duplicates.`);
  }
}

export function validateManifest(value, expectedWorkItemId) {
  if (value === null || typeof value !== "object" || Array.isArray(value)) {
    throw new ContractError("Verification manifest must be a JSON object.");
  }

  const keys = Object.keys(value);
  const unexpectedKey = keys.find((key) => !ALLOWED_MANIFEST_KEYS.has(key));
  if (unexpectedKey !== undefined) {
    throw new ContractError(
      `Verification manifest contains unsupported key: ${unexpectedKey}`,
    );
  }

  if (value.schemaVersion !== 1) {
    throw new ContractError("Verification manifest schemaVersion must be 1.");
  }
  if (
    !isValidWorkItemId(value.workItemId) ||
    value.workItemId !== expectedWorkItemId
  ) {
    throw new ContractError(
      "Verification manifest workItemId does not match the requested ID.",
    );
  }

  assertStringArray(value.requiredCommands, "requiredCommands");
  assertStringArray(value.allowSkippedCommands, "allowSkippedCommands");

  if (value.requiredCommands.length === 0) {
    throw new ContractError("requiredCommands must not be empty.");
  }

  const unknownCommand = value.requiredCommands.find(
    (command) => !VERIFICATION_COMMANDS.has(command),
  );
  if (unknownCommand !== undefined) {
    throw new ContractError(
      `Manifest command is not an allowed verification command: ${unknownCommand}`,
    );
  }

  const invalidSkip = value.allowSkippedCommands.find(
    (command) => !value.requiredCommands.includes(command),
  );
  if (invalidSkip !== undefined) {
    throw new ContractError(
      `allowSkippedCommands entry is not required: ${invalidSkip}`,
    );
  }

  return {
    schemaVersion: 1,
    workItemId: value.workItemId,
    requiredCommands: [...value.requiredCommands],
    allowSkippedCommands: [...value.allowSkippedCommands],
  };
}

export function aggregateStatus(steps) {
  if (steps.some((step) => step.status === "failed")) {
    return "failed";
  }
  if (steps.some((step) => step.status === "passed")) {
    return "passed";
  }
  return "skipped";
}

function sanitizeStep(step) {
  if (!STATUS_VALUES.has(step.status)) {
    throw new ContractError(`Invalid step status: ${step.status}`);
  }

  return {
    name: String(step.name),
    status: step.status,
    exitCode:
      step.exitCode === null || step.exitCode === undefined
        ? null
        : Number(step.exitCode),
    durationMs: Math.max(0, Math.round(Number(step.durationMs) || 0)),
    reason:
      step.reason === null || step.reason === undefined
        ? null
        : String(step.reason),
  };
}

export function createSummary({
  command,
  workItemId,
  repositoryRevision,
  repositoryDirty,
  startedAt,
  finishedAt,
  steps,
  statusOverride = null,
}) {
  const safeSteps = steps.map(sanitizeStep);
  const computedStatus = aggregateStatus(safeSteps);
  const status = statusOverride ?? computedStatus;
  if (!STATUS_VALUES.has(status)) {
    throw new ContractError(`Invalid summary status: ${status}`);
  }

  return {
    schemaVersion: 1,
    command,
    workItemId,
    status,
    repositoryRevision,
    repositoryDirty: Boolean(repositoryDirty),
    startedAt: startedAt.toISOString(),
    finishedAt: finishedAt.toISOString(),
    durationMs: Math.max(0, finishedAt.getTime() - startedAt.getTime()),
    steps: safeSteps,
  };
}

export function createRunId(date, processId, sequence) {
  const timestamp = date.toISOString().replace(/[:.]/g, "-");
  return `${timestamp}-p${processId}-${sequence}`;
}

export function processInvocation(
  executable,
  arguments_,
  platform = process.platform,
) {
  if (platform === "win32" && executable === "corepack") {
    return {
      executable: "cmd.exe",
      arguments: ["/d", "/c", "corepack.cmd", ...arguments_],
    };
  }
  return { executable, arguments: [...arguments_] };
}

export function corepackAvailabilityInvocation(platform = process.platform) {
  return platform === "win32"
    ? { executable: "where.exe", arguments: ["corepack.cmd"] }
    : null;
}

export function dotnetTestInvocations(testSuite) {
  const suites = {
    fast: [
      {
        name: "dotnet-test-fast",
        project:
          "tests/Legivum.Foundation.Tests/Legivum.Foundation.Tests.csproj",
      },
      {
        name: "dotnet-test-identity-access-unit",
        project:
          "tests/Legivum.IdentityAccess.UnitTests/Legivum.IdentityAccess.UnitTests.csproj",
      },
      {
        name: "dotnet-test-catalog-unit",
        project:
          "tests/Legivum.Catalog.UnitTests/Legivum.Catalog.UnitTests.csproj",
      },
      {
        name: "dotnet-test-intake-unit",
        project:
          "tests/Legivum.Intake.UnitTests/Legivum.Intake.UnitTests.csproj",
      },
      {
        name: "dotnet-test-libraries-unit",
        project:
          "tests/Legivum.Libraries.UnitTests/Legivum.Libraries.UnitTests.csproj",
      },
      {
        name: "dotnet-test-reading-unit",
        project:
          "tests/Legivum.Reading.UnitTests/Legivum.Reading.UnitTests.csproj",
      },
      {
        name: "dotnet-test-sync-unit",
        project: "tests/Legivum.Sync.UnitTests/Legivum.Sync.UnitTests.csproj",
      },
      {
        name: "dotnet-test-media-unit",
        project: "tests/Legivum.Media.UnitTests/Legivum.Media.UnitTests.csproj",
      },
    ],
    integration: [
      {
        name: "dotnet-test-api-integration",
        project:
          "tests/Legivum.Api.IntegrationTests/Legivum.Api.IntegrationTests.csproj",
      },
      {
        name: "dotnet-test-persistence-integration",
        project:
          "tests/Legivum.Persistence.IntegrationTests/Legivum.Persistence.IntegrationTests.csproj",
      },
    ],
    architecture: [
      {
        name: "dotnet-test-architecture",
        project:
          "tests/Legivum.Architecture.Tests/Legivum.Architecture.Tests.csproj",
      },
    ],
  };
  const projects = suites[testSuite];
  if (projects === undefined) {
    throw new ContractError(`Unknown .NET test suite: ${testSuite}`);
  }

  const filterOption =
    testSuite === "integration"
      ? "--filter-trait"
      : "--filter-not-trait";

  return projects.map(({ name, project }) => {
    const arguments_ = [
      "test",
      "--project",
      project,
      "--configuration",
      "Release",
    ];
    if (testSuite !== "architecture") {
      arguments_.push("--", filterOption, "Category=Integration");
    }
    return { name, arguments: arguments_ };
  });
}

function passedStep(name, durationMs = 0) {
  return {
    name,
    status: "passed",
    exitCode: 0,
    durationMs,
    reason: null,
  };
}

function failedStep(
  name,
  reason,
  exitCode = EXIT_CODES.verification,
  durationMs = 0,
  failureKind = "verification",
) {
  return {
    name,
    status: "failed",
    exitCode,
    durationMs,
    reason,
    failureKind,
  };
}

function skippedStep(name, reason) {
  return {
    name,
    status: "skipped",
    exitCode: null,
    durationMs: 0,
    reason,
  };
}

async function runProcessStep(name, executable, arguments_, options = {}) {
  const startedAt = Date.now();
  if (executable === "corepack") {
    const availabilityInvocation = corepackAvailabilityInvocation();
    if (availabilityInvocation !== null) {
      try {
        const availability = await captureProcess(
          availabilityInvocation.executable,
          availabilityInvocation.arguments,
        );
        if (availability.code !== 0) {
          return failedStep(
            name,
            "Required executable is unavailable: corepack",
            EXIT_CODES.tooling,
            Date.now() - startedAt,
            "tooling",
          );
        }
      } catch {
        return failedStep(
          name,
          "Required executable is unavailable: corepack",
          EXIT_CODES.tooling,
          Date.now() - startedAt,
          "tooling",
        );
      }
    }
  }
  const invocation = processInvocation(executable, arguments_);

  return new Promise((resolve) => {
    let settled = false;
    const child = spawn(invocation.executable, invocation.arguments, {
      cwd: options.cwd ?? repositoryRoot,
      env: process.env,
      shell: false,
      stdio: "inherit",
    });

    child.once("error", (error) => {
      if (settled) {
        return;
      }
      settled = true;
      resolve(
        failedStep(
          name,
          error.code === "ENOENT"
            ? `Required executable is unavailable: ${executable}`
            : "Child process could not start.",
          EXIT_CODES.tooling,
          Date.now() - startedAt,
          "tooling",
        ),
      );
    });

    child.once("exit", (code, signal) => {
      if (settled) {
        return;
      }
      settled = true;
      const durationMs = Date.now() - startedAt;
      if (code === 0) {
        resolve(passedStep(name, durationMs));
        return;
      }
      resolve(
        failedStep(
          name,
          signal === null
            ? "Child process exited with a non-zero code."
            : `Child process terminated by signal ${signal}.`,
          code ?? EXIT_CODES.verification,
          durationMs,
        ),
      );
    });
  });
}

async function captureProcess(executable, arguments_, options = {}) {
  const invocation = processInvocation(executable, arguments_);

  return new Promise((resolve, reject) => {
    let settled = false;
    const chunks = [];
    const child = spawn(invocation.executable, invocation.arguments, {
      cwd: repositoryRoot,
      env: process.env,
      shell: false,
      stdio: [
        options.input === undefined ? "ignore" : "pipe",
        "pipe",
        "pipe",
      ],
    });

    child.stdout.on("data", (chunk) => chunks.push(chunk));
    child.stderr.on("data", (chunk) => chunks.push(chunk));
    child.once("error", (error) => {
      if (settled) {
        return;
      }
      settled = true;
      reject(error);
    });
    child.once("exit", (code) => {
      if (settled) {
        return;
      }
      settled = true;
      resolve({
        code: code ?? EXIT_CODES.verification,
        output: Buffer.concat(chunks).toString("utf8").trim(),
      });
    });
    if (child.stdin !== null) {
      child.stdin.once("error", (error) => {
        if (settled) {
          return;
        }
        settled = true;
        reject(error);
      });
      child.stdin.end(options.input);
    }
  });
}

async function readPackageManifest() {
  return JSON.parse(
    await readFile(path.join(repositoryRoot, "package.json"), "utf8"),
  );
}

async function hasSolutionProjects() {
  const solution = await readFile(
    path.join(repositoryRoot, "Legivum.slnx"),
    "utf8",
  );
  return /<Project\b/.test(solution);
}

async function runOptionalPackageScript(
  packageManifest,
  scriptName,
  stepName,
  scriptArguments = [],
) {
  if (typeof packageManifest.scripts?.[scriptName] !== "string") {
    return skippedStep(stepName, `Package script is not configured: ${scriptName}`);
  }
  return runProcessStep(stepName, "corepack", [
    "pnpm",
    "run",
    scriptName,
    ...scriptArguments,
  ]);
}

export function packageScriptRequirement(packageManifest, scriptName) {
  if (typeof packageManifest.scripts?.[scriptName] !== "string") {
    return {
      configured: false,
      arguments: null,
      reason: `Required package script is not configured: ${scriptName}`,
    };
  }
  return {
    configured: true,
    arguments: ["pnpm", "run", scriptName],
    reason: null,
  };
}

async function runRequiredPackageScript(packageManifest, scriptName, stepName) {
  const requirement = packageScriptRequirement(packageManifest, scriptName);
  if (!requirement.configured) {
    return failedStep(stepName, requirement.reason);
  }
  return runProcessStep(stepName, "corepack", requirement.arguments);
}

async function toolingJavaScriptFiles() {
  const testDirectory = path.join(repositoryRoot, "scripts", "tests");
  const deploymentDirectory = path.join(
    repositoryRoot,
    "scripts",
    "deployment",
  );
  let testFiles = [];
  try {
    testFiles = (await readdir(testDirectory))
      .filter((file) => file.endsWith(".mjs"))
      .sort()
      .map((file) => path.join("scripts", "tests", file));
  } catch (error) {
    if (error.code !== "ENOENT") {
      throw error;
    }
  }
  let deploymentFiles = [];
  try {
    deploymentFiles = (await readdir(deploymentDirectory))
      .filter((file) => file.endsWith(".mjs"))
      .sort()
      .map((file) => path.join("scripts", "deployment", file));
  } catch (error) {
    if (error.code !== "ENOENT") {
      throw error;
    }
  }
  return [
    path.join("scripts", "legivum.mjs"),
    path.join("scripts", "ci-scope.mjs"),
    ...deploymentFiles,
    ...testFiles,
  ];
}

// The dotnet CLI resolves its version through the repository's global.json, so
// the accepted set is whatever that file's rollForward policy declares. Only
// the policies the repository actually uses are implemented; anything else
// fails closed instead of silently widening the pin.
const SDK_ROLL_FORWARD_POLICIES = new Set(["disable", "latestPatch"]);
const SDK_VERSION_PATTERN =
  /^(\d+)\.(\d+)\.(\d+)(?:-([0-9A-Za-z][0-9A-Za-z.-]*))?$/;

function parseSdkVersion(value) {
  const raw = String(value ?? "").trim();
  const match = SDK_VERSION_PATTERN.exec(raw);
  if (match === null) {
    return null;
  }
  const patch = Number(match[3]);
  return {
    raw,
    major: Number(match[1]),
    minor: Number(match[2]),
    patch,
    featureBand: Math.floor(patch / 100) * 100,
    prerelease: match[4] ?? null,
  };
}

// Never echoes the reported value: the reported string comes from a process the
// runner does not control and can carry local paths.
export function evaluateSdkVersion(actual, sdkConfiguration) {
  const configuration = sdkConfiguration ?? {};
  const policy = configuration.rollForward ?? "latestPatch";

  if (!SDK_ROLL_FORWARD_POLICIES.has(policy)) {
    return {
      accepted: false,
      kind: "configuration",
      reason: "The repository SDK pin uses an unsupported rollForward policy.",
    };
  }

  const pinned = parseSdkVersion(configuration.version);
  if (pinned === null) {
    return {
      accepted: false,
      kind: "configuration",
      reason: "The repository SDK pin is not a valid version.",
    };
  }

  const resolved = parseSdkVersion(actual);
  if (resolved === null) {
    return {
      accepted: false,
      kind: "version",
      reason: "The reported SDK version is not a valid version.",
    };
  }

  if (resolved.prerelease !== null && configuration.allowPrerelease !== true) {
    return {
      accepted: false,
      kind: "version",
      reason: "The repository SDK pin does not allow a prerelease.",
    };
  }

  if (policy === "disable") {
    return resolved.raw === pinned.raw
      ? { accepted: true, kind: null, reason: null }
      : {
          accepted: false,
          kind: "version",
          reason: "The reported SDK version is not the pinned version.",
        };
  }

  const sameFeatureBand =
    resolved.major === pinned.major &&
    resolved.minor === pinned.minor &&
    resolved.featureBand === pinned.featureBand;
  if (!sameFeatureBand) {
    return {
      accepted: false,
      kind: "version",
      reason: "The reported SDK version is outside the pinned feature band.",
    };
  }
  if (resolved.patch < pinned.patch) {
    return {
      accepted: false,
      kind: "version",
      reason: "The reported SDK version is older than the pinned floor.",
    };
  }

  return { accepted: true, kind: null, reason: null };
}

export function exactVersion(expected) {
  return (actual) =>
    actual === expected
      ? { accepted: true, kind: null, reason: null }
      : {
          accepted: false,
          kind: "version",
          reason: "The reported version is not the pinned version.",
        };
}

async function runVersionCheck(name, executable, arguments_, accepts) {
  const startedAt = Date.now();
  try {
    const result = await captureProcess(executable, arguments_);
    if (result.code !== 0) {
      return failedStep(
        name,
        `${executable} version check failed.`,
        result.code,
        Date.now() - startedAt,
        "tooling",
      );
    }
    const actual = result.output.replace(/^v/, "");
    const evaluation = accepts(actual);
    if (!evaluation.accepted) {
      return failedStep(
        name,
        evaluation.kind === "configuration"
          ? evaluation.reason
          : `Required ${executable} version does not match the repository pin.`,
        EXIT_CODES.tooling,
        Date.now() - startedAt,
        "tooling",
      );
    }
    return passedStep(name, Date.now() - startedAt);
  } catch (error) {
    return failedStep(
      name,
      error.code === "ENOENT"
        ? `Required executable is unavailable: ${executable}`
        : `${executable} version check could not start.`,
      EXIT_CODES.tooling,
      Date.now() - startedAt,
      "tooling",
    );
  }
}

async function runFullTreeWhitespaceCheck() {
  const startedAt = Date.now();
  let emptyTree;
  try {
    emptyTree = await captureProcess(
      "git",
      ["hash-object", "-t", "tree", "--stdin"],
      { input: "" },
    );
  } catch {
    return failedStep(
      "git-full-tree-diff-check",
      "Git could not compute an empty tree for the whitespace check.",
      EXIT_CODES.tooling,
      Date.now() - startedAt,
      "tooling",
    );
  }

  if (
    emptyTree.code !== 0 ||
    !/^[0-9a-f]{40,64}$/.test(emptyTree.output)
  ) {
    return failedStep(
      "git-full-tree-diff-check",
      "Git could not compute an empty tree for the whitespace check.",
      EXIT_CODES.tooling,
      Date.now() - startedAt,
      "tooling",
    );
  }

  const step = await runProcessStep(
    "git-full-tree-diff-check",
    "git",
    ["diff", "--check", emptyTree.output, "HEAD"],
  );
  return {
    ...step,
    durationMs: Date.now() - startedAt,
  };
}

export function exitCodeForExecution(status, steps) {
  if (status !== "failed") {
    return EXIT_CODES.success;
  }
  return steps.some(
    (step) => step.status === "failed" && step.failureKind === "tooling",
  )
    ? EXIT_CODES.tooling
    : EXIT_CODES.verification;
}

// Tells the workflow which gates this change needs. Outside a pull request, or
// when the change cannot be read, the answer is every gate.
async function runCiScope() {
  const startedAt = Date.now();
  const eventName = process.env.GITHUB_EVENT_NAME ?? "";
  const diff =
    eventName === "pull_request"
      ? await readPullRequestDiff((arguments_) =>
          captureProcess("git", arguments_),
        )
      : null;
  const line = `server=${String(affectsServer({ eventName, diff }))}`;
  console.log(line);
  if (process.env.GITHUB_OUTPUT) {
    await appendFile(process.env.GITHUB_OUTPUT, `${line}\n`, "utf8");
  }
  return passedStep("ci-scope", Date.now() - startedAt);
}

async function executeLeafCommand(command, { shard = null } = {}) {
  const packageManifest = await readPackageManifest();
  const solutionHasProjects = await hasSolutionProjects();

  switch (command) {
    case "bootstrap": {
      const expectedNode = packageManifest.engines.node;
      const expectedPnpm = packageManifest.engines.pnpm;
      const globalConfiguration = JSON.parse(
        await readFile(path.join(repositoryRoot, "global.json"), "utf8"),
      );
      const steps = [
        process.versions.node === expectedNode
          ? passedStep("node-version")
          : failedStep(
              "node-version",
              `Expected ${expectedNode}; received ${process.versions.node}.`,
              EXIT_CODES.tooling,
            ),
        await runVersionCheck(
          "dotnet-version",
          "dotnet",
          ["--version"],
          (actual) => evaluateSdkVersion(actual, globalConfiguration.sdk),
        ),
        await runVersionCheck(
          "pnpm-version",
          "corepack",
          ["pnpm", "--version"],
          exactVersion(expectedPnpm),
        ),
      ];
      if (steps.some((step) => step.status === "failed")) {
        return steps;
      }
      steps.push(
        await runProcessStep("dotnet-tool-restore", "dotnet", [
          "tool",
          "restore",
        ]),
      );
      steps.push(
        await runProcessStep("dotnet-restore", "dotnet", [
          "restore",
          "Legivum.slnx",
        ]),
      );
      steps.push(
        await runProcessStep("pnpm-install", "corepack", [
          "pnpm",
          "install",
          "--frozen-lockfile",
          "--ignore-scripts",
        ]),
      );
      return steps;
    }

    case "format": {
      return [
        solutionHasProjects
          ? await runProcessStep("dotnet-format", "dotnet", [
              "format",
              "Legivum.slnx",
              "--no-restore",
            ])
          : skippedStep("dotnet-format", "The solution has no .NET projects."),
        await runOptionalPackageScript(
          packageManifest,
          "format",
          "package-format",
        ),
      ];
    }

    case "format-check": {
      return [
        await runFullTreeWhitespaceCheck(),
        await runProcessStep("git-index-diff-check", "git", [
          "diff",
          "--cached",
          "--check",
        ]),
        await runProcessStep("git-worktree-diff-check", "git", [
          "diff",
          "--check",
        ]),
        solutionHasProjects
          ? await runProcessStep("dotnet-format-check", "dotnet", [
              "format",
              "Legivum.slnx",
              "--no-restore",
              "--verify-no-changes",
            ])
          : skippedStep(
              "dotnet-format-check",
              "The solution has no .NET projects.",
            ),
        await runOptionalPackageScript(
          packageManifest,
          "format:check",
          "package-format-check",
        ),
      ];
    }

    case "lint": {
      const steps = [];
      for (const file of await toolingJavaScriptFiles()) {
        steps.push(
          await runProcessStep(`node-check:${file}`, process.execPath, [
            "--check",
            file,
          ]),
        );
      }
      steps.push(
        await runOptionalPackageScript(packageManifest, "lint", "package-lint"),
      );
      return steps;
    }

    case "typecheck": {
      return [
        solutionHasProjects
          ? await runProcessStep("dotnet-build", "dotnet", [
              "build",
              "Legivum.slnx",
              "--configuration",
              "Release",
            ])
          : skippedStep("dotnet-build", "The solution has no .NET projects."),
        await runOptionalPackageScript(
          packageManifest,
          "typecheck",
          "package-typecheck",
        ),
      ];
    }

    case "test-fast": {
      const testFiles = (await toolingJavaScriptFiles()).filter((file) =>
        file.startsWith(path.join("scripts", "tests")),
      );
      const steps = [
        testFiles.length === 0
          ? skippedStep("tooling-tests", "No tooling tests are configured.")
          : await runProcessStep("tooling-tests", process.execPath, [
              "--test",
              ...testFiles,
            ]),
      ];
      if (solutionHasProjects) {
        for (const invocation of dotnetTestInvocations("fast")) {
          steps.push(
            await runProcessStep(
              invocation.name,
              "dotnet",
              invocation.arguments,
            ),
          );
        }
      } else {
        steps.push(
          skippedStep(
            "dotnet-test-fast",
            "The solution has no .NET test projects.",
          ),
        );
      }
      steps.push(
        await runOptionalPackageScript(
          packageManifest,
          "test:fast",
          "package-test-fast",
        ),
      );
      return steps;
    }

    case "test-integration": {
      const steps = [];
      if (solutionHasProjects) {
        for (const invocation of dotnetTestInvocations("integration")) {
          steps.push(
            await runProcessStep(
              invocation.name,
              "dotnet",
              invocation.arguments,
            ),
          );
        }
      } else {
        steps.push(
          skippedStep(
            "dotnet-test-integration",
            "The solution has no .NET test projects.",
          ),
        );
      }
      steps.push(
        await runOptionalPackageScript(
          packageManifest,
          "test:integration",
          "package-test-integration",
        ),
      );
      return steps;
    }
    case "test-architecture": {
      const steps = [];
      if (solutionHasProjects) {
        for (const invocation of dotnetTestInvocations("architecture")) {
          steps.push(
            await runProcessStep(
              invocation.name,
              "dotnet",
              invocation.arguments,
            ),
          );
        }
      } else {
        steps.push(
          failedStep(
            "dotnet-test-architecture",
            "The required .NET architecture test project is unavailable.",
          ),
        );
      }
      steps.push(
        await runRequiredPackageScript(
          packageManifest,
          "test:architecture",
          "frontend-test-architecture",
        ),
      );
      return steps;
    }
    case "test-contract":
      return [
        await runOptionalPackageScript(
          packageManifest,
          "test:contract",
          "package-test-contract",
        ),
      ];
    case "test-e2e":
      return [
        await runOptionalPackageScript(
          packageManifest,
          "test:e2e",
          "package-test-e2e",
          shard === null ? [] : [`--shard=${shard}`],
        ),
      ];
    case "test-migration":
      return [
        await runOptionalPackageScript(
          packageManifest,
          "test:migration",
          "package-test-migration",
        ),
      ];
    case "test-security":
      return [
        await runRequiredPackageScript(
          packageManifest,
          "test:security",
          "package-test-security",
        ),
      ];

    case "test-deployment":
      return [
        await runRequiredPackageScript(
          packageManifest,
          "test:deployment",
          "package-test-deployment",
        ),
      ];
    case "test-performance-smoke": {
      const steps = [
        await runRequiredPackageScript(
          packageManifest,
          "test:performance:smoke",
          "package-test-performance-smoke",
        ),
      ];
      // Keep the two PostgreSQL probes serial: concurrent fixture setup or
      // hashing would contaminate the latency samples on the same runner.
      if (solutionHasProjects) {
        for (const [name, testClass] of [
          ["no-cover-list", "*NoCoverBookListPerformanceTests"],
          ["private-cover-api", "*BookCoverIntegrationTests"],
        ]) {
          steps.push(
            await runProcessStep(`dotnet-performance-${name}`, "dotnet", [
              "test",
              "--project",
              "tests/Legivum.Api.IntegrationTests/Legivum.Api.IntegrationTests.csproj",
              "--configuration",
              "Release",
              "--",
              "--filter-trait",
              "Category=Performance",
              "--filter-class",
              testClass,
            ]),
          );
        }
      }
      return steps;
    }

    case "test-recovery":
      return [
        await runRequiredPackageScript(
          packageManifest,
          "test:recovery",
          "package-test-recovery",
        ),
      ];

    case "build-production": {
      return [
        solutionHasProjects
          ? await runProcessStep("dotnet-build-production", "dotnet", [
              "build",
              "Legivum.slnx",
              "--configuration",
              "Release",
            ])
          : skippedStep(
              "dotnet-build-production",
              "The solution has no .NET projects.",
            ),
        await runOptionalPackageScript(
          packageManifest,
          "build",
          "package-build-production",
        ),
      ];
    }

    case "ci-scope":
      return [await runCiScope()];

    default:
      throw new ContractError(`Command cannot execute as a leaf: ${command}`);
  }
}

async function executeVerify() {
  const commands = ["format-check", "lint", "typecheck", "test-fast"];
  const steps = [];
  for (const command of commands) {
    const commandSteps = await executeLeafCommand(command);
    steps.push(
      ...commandSteps.map((step) => ({
        ...step,
        name: `${command}:${step.name}`,
      })),
    );
    if (commandSteps.some((step) => step.status === "failed")) {
      break;
    }
  }
  return { steps, statusOverride: null };
}

async function readVerificationManifest(workItemId) {
  const manifestPath = path.join(
    repositoryRoot,
    ".legivum",
    "verification",
    `${workItemId}.json`,
  );

  let parsed;
  try {
    parsed = JSON.parse(await readFile(manifestPath, "utf8"));
  } catch (error) {
    if (error.code === "ENOENT") {
      throw new ContractError(
        `Verification manifest does not exist for ${workItemId}.`,
      );
    }
    if (error instanceof SyntaxError) {
      throw new ContractError(
        `Verification manifest is not valid JSON for ${workItemId}.`,
      );
    }
    throw error;
  }

  return validateManifest(parsed, workItemId);
}

async function executeWorkItemVerification(workItemId) {
  const manifest = await readVerificationManifest(workItemId);
  const allowSkipped = new Set(manifest.allowSkippedCommands);
  const steps = [];
  let policyFailed = false;

  for (const command of manifest.requiredCommands) {
    const commandSteps = await executeLeafCommand(command);
    const commandStatus = aggregateStatus(commandSteps);
    steps.push(
      ...commandSteps.map((step) => ({
        ...step,
        name: `${command}:${step.name}`,
      })),
    );

    if (commandStatus === "failed") {
      policyFailed = true;
      steps.push(
        failedStep(
          `policy:${command}`,
          "A required command failed.",
          EXIT_CODES.verification,
        ),
      );
      break;
    }

    if (commandStatus === "skipped" && !allowSkipped.has(command)) {
      policyFailed = true;
      steps.push(
        failedStep(
          `policy:${command}`,
          "A required command was skipped without manifest permission.",
          EXIT_CODES.verification,
        ),
      );
      break;
    }

    steps.push(
      passedStep(
        `policy:${command}`,
        0,
      ),
    );
  }

  return {
    steps,
    statusOverride: policyFailed ? "failed" : "passed",
  };
}

async function repositoryState() {
  const revision = await captureProcess("git", ["rev-parse", "HEAD"]);
  const status = await captureProcess("git", ["status", "--porcelain"]);
  if (revision.code !== 0 || status.code !== 0) {
    throw new ContractError(
      "Git repository state could not be read.",
      EXIT_CODES.tooling,
    );
  }
  return {
    repositoryRevision: revision.output,
    repositoryDirty: status.output.length > 0,
  };
}

async function writeSummary(summary, now) {
  const runId = createRunId(now, process.pid, ++runSequence);
  const artifactDirectory = path.join(
    repositoryRoot,
    "artifacts",
    "verification",
    runId,
  );
  const artifactPath = path.join(artifactDirectory, "summary.json");
  await mkdir(artifactDirectory, { recursive: true });
  await writeFile(artifactPath, `${JSON.stringify(summary, null, 2)}\n`, {
    encoding: "utf8",
    flag: "wx",
  });
  return path.relative(repositoryRoot, artifactPath).split(path.sep).join("/");
}

export async function runCli(arguments_, now = () => new Date()) {
  const parsed = parseCliArguments(arguments_);
  const packageManifest = await readPackageManifest();
  if (process.versions.node !== packageManifest.engines.node) {
    throw new ContractError(
      `Expected Node.js ${packageManifest.engines.node}; received ${process.versions.node}.`,
      EXIT_CODES.tooling,
    );
  }

  const startedAt = now();
  let execution;
  if (parsed.command === "verify") {
    execution = await executeVerify();
  } else if (parsed.command === "verify-work-item") {
    execution = await executeWorkItemVerification(parsed.workItemId);
  } else {
    execution = {
      steps: await executeLeafCommand(parsed.command, {
        shard: parsed.shard,
      }),
      statusOverride: null,
    };
  }
  const finishedAt = now();
  const state = await repositoryState();
  const summary = createSummary({
    command: parsed.command,
    workItemId: parsed.workItemId,
    ...state,
    startedAt,
    finishedAt,
    steps: execution.steps,
    statusOverride: execution.statusOverride,
  });

  let artifactPath;
  try {
    artifactPath = await writeSummary(summary, finishedAt);
  } catch {
    throw new ContractError(
      "Verification artifact could not be written.",
      EXIT_CODES.tooling,
    );
  }

  console.log(`Verification status: ${summary.status}`);
  console.log(`Verification artifact: ${artifactPath}`);

  return exitCodeForExecution(summary.status, execution.steps);
}

function isMainModule() {
  if (process.argv[1] === undefined) {
    return false;
  }
  return pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url;
}

if (isMainModule()) {
  try {
    process.exitCode = await runCli(process.argv.slice(2));
  } catch (error) {
    if (error instanceof ContractError) {
      console.error(error.message);
      process.exitCode = error.exitCode;
    } else {
      console.error("Unexpected repository command failure.");
      process.exitCode = EXIT_CODES.tooling;
    }
  }
}
