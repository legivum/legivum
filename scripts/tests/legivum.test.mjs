import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import {
  chmod,
  cp,
  mkdir,
  mkdtemp,
  readFile,
  readdir,
  rm,
  symlink,
  writeFile,
} from "node:fs/promises";
import { tmpdir } from "node:os";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";

import {
  COMMANDS,
  ContractError,
  EXIT_CODES,
  aggregateStatus,
  corepackAvailabilityInvocation,
  createRunId,
  createSummary,
  dotnetTestInvocations,
  evaluateSdkVersion,
  exitCodeForExecution,
  isValidWorkItemId,
  parseCliArguments,
  packageScriptRequirement,
  processInvocation,
  validateManifest,
} from "../legivum.mjs";

const testDirectory = path.dirname(fileURLToPath(import.meta.url));
const repositoryRoot = path.resolve(testDirectory, "../..");

function runFixtureCommand(executable, arguments_, cwd) {
  const result = spawnSync(executable, arguments_, {
    cwd,
    encoding: "utf8",
  });
  assert.equal(
    result.status,
    0,
    `${executable} ${arguments_.join(" ")} failed:\n${result.stderr}`,
  );
}

async function createCliFixture(prefix) {
  const fixtureRoot = await mkdtemp(path.join(tmpdir(), prefix));
  await mkdir(path.join(fixtureRoot, "scripts"), { recursive: true });
  for (const file of ["legivum.mjs", "ci-scope.mjs"]) {
    await cp(
      path.join(repositoryRoot, "scripts", file),
      path.join(fixtureRoot, "scripts", file),
    );
  }
  await writeFile(
    path.join(fixtureRoot, "package.json"),
    `${JSON.stringify(
      {
        engines: {
          node: process.versions.node,
          pnpm: "11.17.0",
        },
        scripts: {},
      },
      null,
      2,
    )}\n`,
  );
  await writeFile(
    path.join(fixtureRoot, "Legivum.slnx"),
    "<Solution></Solution>\n",
  );
  runFixtureCommand("git", ["init", "--quiet"], fixtureRoot);
  return fixtureRoot;
}

function commitFixture(fixtureRoot, message) {
  runFixtureCommand("git", ["add", "--all"], fixtureRoot);
  runFixtureCommand(
    "git",
    [
      "-c",
      "user.name=Legivum Tests",
      "-c",
      "user.email=tests@example.invalid",
      "commit",
      "--quiet",
      `--message=${message}`,
    ],
    fixtureRoot,
  );
}

async function readSingleArtifact(fixtureRoot) {
  const artifactRoot = path.join(fixtureRoot, "artifacts", "verification");
  const artifactDirectories = await readdir(artifactRoot);
  assert.equal(artifactDirectories.length, 1);
  const artifactPath = path.join(
    artifactRoot,
    artifactDirectories[0],
    "summary.json",
  );
  return {
    path: artifactPath,
    raw: await readFile(artifactPath, "utf8"),
  };
}

test("command surface contains every canonical command", () => {
  assert.deepEqual(
    [...COMMANDS],
    [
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
    ],
  );
});

test("parseCliArguments accepts a leaf command", () => {
  assert.deepEqual(parseCliArguments(["lint"]), {
    command: "lint",
    workItemId: null,
  });
});

test("parseCliArguments requires exactly one work-item ID", () => {
  assert.deepEqual(parseCliArguments(["verify-work-item", "M0-CMD-001"]), {
    command: "verify-work-item",
    workItemId: "M0-CMD-001",
  });

  assert.throws(
    () => parseCliArguments(["verify-work-item"]),
    (error) =>
      error instanceof ContractError && error.exitCode === EXIT_CODES.usage,
  );
  assert.throws(
    () => parseCliArguments(["verify-work-item", "M0-CMD-001", "extra"]),
    ContractError,
  );
});

test("parseCliArguments rejects unknown commands and extra arguments", () => {
  assert.throws(() => parseCliArguments(["unknown-command"]), ContractError);
  assert.throws(() => parseCliArguments(["lint", "extra"]), ContractError);
});

test("test-e2e accepts one valid shard and nothing else", () => {
  assert.deepEqual(parseCliArguments(["test-e2e"]), {
    command: "test-e2e",
    workItemId: null,
  });
  assert.equal(parseCliArguments(["test-e2e", "2/2"]).shard, "2/2");
  for (const rest of [["3/2"], ["0/2"], ["--ui"], ["1/2", "2/2"], [""]]) {
    assert.throws(
      () => parseCliArguments(["test-e2e", ...rest]),
      ContractError,
    );
  }
});

test("work-item IDs reject path traversal and ambiguous values", () => {
  assert.equal(isValidWorkItemId("M0-CMD-001"), true);
  assert.equal(isValidWorkItemId("../M0-CMD-001"), false);
  assert.equal(isValidWorkItemId("m0-cmd-001"), false);
  assert.equal(isValidWorkItemId("M0/CMD"), false);
  assert.equal(isValidWorkItemId("A"), false);
});

test("validateManifest accepts semantic verification commands", () => {
  assert.deepEqual(
    validateManifest(
      {
        schemaVersion: 1,
        workItemId: "M0-CMD-001",
        requiredCommands: ["format-check", "lint", "test-fast"],
        allowSkippedCommands: ["format-check"],
      },
      "M0-CMD-001",
    ),
    {
      schemaVersion: 1,
      workItemId: "M0-CMD-001",
      requiredCommands: ["format-check", "lint", "test-fast"],
      allowSkippedCommands: ["format-check"],
    },
  );
});

test("validateManifest rejects executable injection and invalid policy", () => {
  const valid = {
    schemaVersion: 1,
    workItemId: "M0-CMD-001",
    requiredCommands: ["lint"],
    allowSkippedCommands: [],
  };

  assert.throws(
    () => validateManifest({ ...valid, executable: "sh" }, "M0-CMD-001"),
    ContractError,
  );
  assert.throws(
    () =>
      validateManifest(
        { ...valid, requiredCommands: ["verify"] },
        "M0-CMD-001",
      ),
    ContractError,
  );
  assert.throws(
    () =>
      validateManifest(
        { ...valid, requiredCommands: ["lint", "lint"] },
        "M0-CMD-001",
      ),
    ContractError,
  );
  assert.throws(
    () =>
      validateManifest(
        { ...valid, allowSkippedCommands: ["test-e2e"] },
        "M0-CMD-001",
      ),
    ContractError,
  );
  assert.throws(() => validateManifest(valid, "M0-OTHER-001"), ContractError);
});

test("aggregateStatus fails on failure and skips only without passed work", () => {
  assert.equal(aggregateStatus([{ status: "passed" }]), "passed");
  assert.equal(aggregateStatus([{ status: "skipped" }]), "skipped");
  assert.equal(
    aggregateStatus([{ status: "passed" }, { status: "skipped" }]),
    "passed",
  );
  assert.equal(
    aggregateStatus([{ status: "skipped" }, { status: "failed" }]),
    "failed",
  );
});

test("exitCodeForExecution distinguishes verification and tooling failures", () => {
  assert.equal(exitCodeForExecution("passed", []), EXIT_CODES.success);
  assert.equal(
    exitCodeForExecution("failed", [
      { status: "failed", failureKind: "verification" },
    ]),
    EXIT_CODES.verification,
  );
  assert.equal(
    exitCodeForExecution("failed", [
      { status: "failed", failureKind: "tooling" },
    ]),
    EXIT_CODES.tooling,
  );
});

test("processInvocation uses a fixed Windows host for the Corepack shim", () => {
  assert.deepEqual(
    processInvocation("corepack", ["pnpm", "--version"], "win32"),
    {
      executable: "cmd.exe",
      arguments: ["/d", "/c", "corepack.cmd", "pnpm", "--version"],
    },
  );
  assert.deepEqual(
    processInvocation("corepack", ["pnpm", "--version"], "linux"),
    {
      executable: "corepack",
      arguments: ["pnpm", "--version"],
    },
  );
  assert.deepEqual(
    processInvocation("git", ["status", "--porcelain"], "win32"),
    {
      executable: "git",
      arguments: ["status", "--porcelain"],
    },
  );
  assert.deepEqual(corepackAvailabilityInvocation("win32"), {
    executable: "where.exe",
    arguments: ["corepack.cmd"],
  });
  assert.equal(corepackAvailabilityInvocation("linux"), null);
});

test("dotnet test suites target isolated projects and fail on zero tests", () => {
  assert.deepEqual(dotnetTestInvocations("fast"), [
    {
      name: "dotnet-test-fast",
      arguments: [
        "test",
        "--project",
        "tests/Legivum.Foundation.Tests/Legivum.Foundation.Tests.csproj",
        "--configuration",
        "Release",
        "--",
        "--filter-not-trait",
        "Category=Integration",
      ],
    },
    {
      name: "dotnet-test-identity-access-unit",
      arguments: [
        "test",
        "--project",
        "tests/Legivum.IdentityAccess.UnitTests/Legivum.IdentityAccess.UnitTests.csproj",
        "--configuration",
        "Release",
        "--",
        "--filter-not-trait",
        "Category=Integration",
      ],
    },
    {
      name: "dotnet-test-catalog-unit",
      arguments: [
        "test",
        "--project",
        "tests/Legivum.Catalog.UnitTests/Legivum.Catalog.UnitTests.csproj",
        "--configuration",
        "Release",
        "--",
        "--filter-not-trait",
        "Category=Integration",
      ],
    },
    {
      name: "dotnet-test-intake-unit",
      arguments: [
        "test",
        "--project",
        "tests/Legivum.Intake.UnitTests/Legivum.Intake.UnitTests.csproj",
        "--configuration",
        "Release",
        "--",
        "--filter-not-trait",
        "Category=Integration",
      ],
    },
    {
      name: "dotnet-test-libraries-unit",
      arguments: [
        "test",
        "--project",
        "tests/Legivum.Libraries.UnitTests/Legivum.Libraries.UnitTests.csproj",
        "--configuration",
        "Release",
        "--",
        "--filter-not-trait",
        "Category=Integration",
      ],
    },
    {
      name: "dotnet-test-reading-unit",
      arguments: [
        "test",
        "--project",
        "tests/Legivum.Reading.UnitTests/Legivum.Reading.UnitTests.csproj",
        "--configuration",
        "Release",
        "--",
        "--filter-not-trait",
        "Category=Integration",
      ],
    },
    {
      name: "dotnet-test-sync-unit",
      arguments: [
        "test",
        "--project",
        "tests/Legivum.Sync.UnitTests/Legivum.Sync.UnitTests.csproj",
        "--configuration",
        "Release",
        "--",
        "--filter-not-trait",
        "Category=Integration",
      ],
    },
    {
      name: "dotnet-test-media-unit",
      arguments: [
        "test",
        "--project",
        "tests/Legivum.Media.UnitTests/Legivum.Media.UnitTests.csproj",
        "--configuration",
        "Release",
        "--",
        "--filter-not-trait",
        "Category=Integration",
      ],
    },
  ]);
  assert.equal(
    dotnetTestInvocations("integration").some((invocation) =>
      invocation.arguments.includes("--ignore-exit-code"),
    ),
    false,
  );
  assert.throws(() => dotnetTestInvocations("unknown"), ContractError);
});

test("integration suite includes API and PostgreSQL test projects", () => {
  assert.deepEqual(dotnetTestInvocations("integration"), [
    {
      name: "dotnet-test-api-integration",
      arguments: [
        "test",
        "--project",
        "tests/Legivum.Api.IntegrationTests/Legivum.Api.IntegrationTests.csproj",
        "--configuration",
        "Release",
        "--",
        "--filter-trait",
        "Category=Integration",
      ],
    },
    {
      name: "dotnet-test-persistence-integration",
      arguments: [
        "test",
        "--project",
        "tests/Legivum.Persistence.IntegrationTests/Legivum.Persistence.IntegrationTests.csproj",
        "--configuration",
        "Release",
        "--",
        "--filter-trait",
        "Category=Integration",
      ],
    },
  ]);
});

test("architecture suite targets its isolated project", () => {
  assert.deepEqual(dotnetTestInvocations("architecture"), [
    {
      name: "dotnet-test-architecture",
      arguments: [
        "test",
        "--project",
        "tests/Legivum.Architecture.Tests/Legivum.Architecture.Tests.csproj",
        "--configuration",
        "Release",
      ],
    },
  ]);
});

test("every .NET test project belongs to a suite", async () => {
  // A project missing here still compiles in CI, so nothing shows that its
  // tests never run. Performance projects have their own command.
  const projects = (
    await readdir(path.join(repositoryRoot, "tests"), { withFileTypes: true })
  )
    .filter((entry) => entry.isDirectory())
    .map((entry) => entry.name)
    .filter((name) => !name.endsWith(".PerformanceTests"))
    .map((name) => `tests/${name}/${name}.csproj`);
  const run = ["fast", "integration", "architecture"].flatMap((suite) =>
    dotnetTestInvocations(suite).map(({ arguments: arguments_ }) =>
      arguments_.at(arguments_.indexOf("--project") + 1),
    ),
  );
  assert.deepEqual(run.sort(), projects.sort());
});

test("required package scripts cannot become silent architecture skips", () => {
  assert.deepEqual(
    packageScriptRequirement(
      { scripts: { "test:architecture": "run-architecture" } },
      "test:architecture",
    ),
    {
      configured: true,
      arguments: ["pnpm", "run", "test:architecture"],
      reason: null,
    },
  );
  assert.deepEqual(
    packageScriptRequirement({ scripts: {} }, "test:architecture"),
    {
      configured: false,
      arguments: null,
      reason: "Required package script is not configured: test:architecture",
    },
  );
});

test("deployment, recovery, and security package scripts are mandatory targets", () => {
  for (const scriptName of [
    "test:deployment",
    "test:recovery",
    "test:security",
  ]) {
    assert.deepEqual(packageScriptRequirement({ scripts: {} }, scriptName), {
      configured: false,
      arguments: null,
      reason: `Required package script is not configured: ${scriptName}`,
    });
  }
});

test("repository package scripts use the guarded deployment entrypoints", async () => {
  const packageManifest = JSON.parse(
    await readFile(path.join(repositoryRoot, "package.json"), "utf8"),
  );

  assert.equal(
    packageManifest.scripts["test:recovery"],
    "node ./scripts/recovery/recovery-smoke.mjs",
  );
  assert.equal(
    packageManifest.scripts["test:deployment"],
    "node ./scripts/deployment/deployment-smoke.mjs",
  );
  assert.equal(
    packageManifest.scripts["test:security"],
    "node ./scripts/deployment/security-scan.mjs",
  );
});

test("deployment, recovery, security and performance commands reject missing targets", async () => {
  for (const [command, expectedStep] of [
    ["test-deployment", "package-test-deployment"],
    ["test-recovery", "package-test-recovery"],
    ["test-security", "package-test-security"],
    ["test-performance-smoke", "package-test-performance-smoke"],
  ]) {
    const fixtureRoot = await createCliFixture(`legivum-${command}-target-`);
    try {
      commitFixture(fixtureRoot, `Initialize ${command} fixture`);

      const result = spawnSync(
        process.execPath,
        [path.join(fixtureRoot, "scripts", "legivum.mjs"), command],
        { cwd: fixtureRoot, encoding: "utf8" },
      );

      assert.equal(result.status, EXIT_CODES.verification);
      const artifact = await readSingleArtifact(fixtureRoot);
      const summary = JSON.parse(artifact.raw);
      assert.equal(summary.status, "failed");
      assert.deepEqual(
        summary.steps.map(({ name, status }) => ({ name, status })),
        [{ name: expectedStep, status: "failed" }],
      );
    } finally {
      await rm(fixtureRoot, { recursive: true, force: true });
    }
  }
});

test("architecture command fails instead of skipping missing targets", async () => {
  const fixtureRoot = await createCliFixture("legivum-architecture-targets-");
  try {
    commitFixture(fixtureRoot, "Initialize architecture fixture");

    const result = spawnSync(
      process.execPath,
      [path.join(fixtureRoot, "scripts", "legivum.mjs"), "test-architecture"],
      { cwd: fixtureRoot, encoding: "utf8" },
    );

    assert.equal(result.status, EXIT_CODES.verification);
    const artifact = await readSingleArtifact(fixtureRoot);
    const summary = JSON.parse(artifact.raw);
    assert.equal(summary.status, "failed");
    assert.deepEqual(
      summary.steps.map(({ name, status }) => ({ name, status })),
      [
        { name: "dotnet-test-architecture", status: "failed" },
        { name: "frontend-test-architecture", status: "failed" },
      ],
    );
  } finally {
    await rm(fixtureRoot, { recursive: true, force: true });
  }
});

test("createSummary returns schema-safe low-risk metadata", () => {
  const summary = createSummary({
    command: "lint",
    workItemId: null,
    repositoryRevision: "a".repeat(40),
    repositoryDirty: false,
    startedAt: new Date("2026-07-28T10:00:00.000Z"),
    finishedAt: new Date("2026-07-28T10:00:00.125Z"),
    steps: [
      {
        name: "node-check",
        status: "passed",
        exitCode: 0,
        durationMs: 125,
        reason: null,
        output: "must not leak",
        cwd: "/must/not/leak",
      },
    ],
  });

  assert.deepEqual(summary, {
    schemaVersion: 1,
    command: "lint",
    workItemId: null,
    status: "passed",
    repositoryRevision: "a".repeat(40),
    repositoryDirty: false,
    startedAt: "2026-07-28T10:00:00.000Z",
    finishedAt: "2026-07-28T10:00:00.125Z",
    durationMs: 125,
    steps: [
      {
        name: "node-check",
        status: "passed",
        exitCode: 0,
        durationMs: 125,
        reason: null,
      },
    ],
  });
});

test("createRunId is path-safe and collision-resistant within a process", () => {
  const first = createRunId(new Date("2026-07-28T10:11:12.345Z"), 42, 1);
  const second = createRunId(new Date("2026-07-28T10:11:12.345Z"), 42, 2);

  assert.match(first, /^[0-9TZ-]+-p42-1$/);
  assert.notEqual(first, second);
  assert.equal(first.includes("/"), false);
  assert.equal(first.includes("\\"), false);
});

test("CLI rejects unknown commands and traversal before execution", () => {
  for (const arguments_ of [
    ["scripts/legivum.mjs", "unknown-command"],
    ["scripts/legivum.mjs", "verify-work-item", "../invalid"],
  ]) {
    const result = spawnSync(process.execPath, arguments_, {
      cwd: repositoryRoot,
      encoding: "utf8",
    });

    assert.equal(result.status, EXIT_CODES.usage);
    assert.equal(result.signal, null);
    assert.equal(result.stdout, "");
    assert.match(result.stderr, /Unknown command|safe work-item ID/);
  }
});

test("Unix wrapper forwards arguments to the canonical engine", () => {
  const result = spawnSync(
    path.join(repositoryRoot, "scripts", "legivum"),
    ["unknown-command"],
    {
      cwd: repositoryRoot,
      encoding: "utf8",
    },
  );

  assert.equal(result.status, EXIT_CODES.usage);
  assert.match(result.stderr, /Unknown command: unknown-command/);
});

test(
  "Unix wrapper reports a tooling error when Node is unavailable",
  { skip: process.platform === "win32" },
  async () => {
    const fixturePath = await mkdtemp(
      path.join(tmpdir(), "legivum-wrapper-path-"),
    );

    try {
      await symlink("/bin/sh", path.join(fixturePath, "sh"));
      const result = spawnSync(
        path.join(repositoryRoot, "scripts", "legivum"),
        ["lint"],
        {
          cwd: repositoryRoot,
          encoding: "utf8",
          env: { ...process.env, PATH: fixturePath },
        },
      );

      assert.equal(result.status, EXIT_CODES.tooling);
      assert.match(result.stderr, /Required executable is unavailable: node/);
    } finally {
      await rm(fixturePath, { recursive: true, force: true });
    }
  },
);

test("PowerShell wrapper delegates to the canonical engine with all arguments", async () => {
  const wrapper = await readFile(
    path.join(repositoryRoot, "scripts", "legivum.ps1"),
    "utf8",
  );

  assert.match(wrapper, /Join-Path \$PSScriptRoot "legivum\.mjs"/);
  assert.match(wrapper, /@args/);
  assert.match(wrapper, /Get-Command node/);
  assert.match(wrapper, /exit 3/);
  assert.match(wrapper, /exit \$LASTEXITCODE/);
});

test("work-item CLI fails when a required command is entirely skipped", async () => {
  const fixtureRoot = await mkdtemp(
    path.join(tmpdir(), "legivum-skipped-command-"),
  );

  try {
    await mkdir(path.join(fixtureRoot, ".legivum", "verification"), {
      recursive: true,
    });
    await mkdir(path.join(fixtureRoot, "scripts"), { recursive: true });
    for (const file of ["legivum.mjs", "ci-scope.mjs"]) {
      await cp(
        path.join(repositoryRoot, "scripts", file),
        path.join(fixtureRoot, "scripts", file),
      );
    }
    await writeFile(
      path.join(fixtureRoot, "package.json"),
      `${JSON.stringify(
        {
          engines: {
            node: process.versions.node,
            pnpm: "11.17.0",
          },
          scripts: {},
        },
        null,
        2,
      )}\n`,
    );
    await writeFile(
      path.join(fixtureRoot, "Legivum.slnx"),
      "<Solution></Solution>\n",
    );
    await writeFile(
      path.join(fixtureRoot, ".legivum", "verification", "TEST-SKIP-001.json"),
      `${JSON.stringify(
        {
          schemaVersion: 1,
          workItemId: "TEST-SKIP-001",
          requiredCommands: ["test-integration"],
          allowSkippedCommands: [],
        },
        null,
        2,
      )}\n`,
    );

    runFixtureCommand("git", ["init", "--quiet"], fixtureRoot);
    runFixtureCommand(
      "git",
      [
        "-c",
        "user.name=Legivum Tests",
        "-c",
        "user.email=tests@example.invalid",
        "commit",
        "--allow-empty",
        "--quiet",
        "--message=Initialize fixture",
      ],
      fixtureRoot,
    );

    const result = spawnSync(
      process.execPath,
      ["scripts/legivum.mjs", "verify-work-item", "TEST-SKIP-001"],
      {
        cwd: fixtureRoot,
        encoding: "utf8",
      },
    );

    assert.equal(result.status, EXIT_CODES.verification);
    assert.match(result.stdout, /Verification status: failed/);
    const artifactDirectories = await readdir(
      path.join(fixtureRoot, "artifacts", "verification"),
    );
    assert.equal(artifactDirectories.length, 1);
    const summary = JSON.parse(
      await readFile(
        path.join(
          fixtureRoot,
          "artifacts",
          "verification",
          artifactDirectories[0],
          "summary.json",
        ),
        "utf8",
      ),
    );
    assert.equal(summary.status, "failed");
    assert.equal(
      summary.steps.some(
        (step) =>
          step.name === "policy:test-integration" && step.status === "failed",
      ),
      true,
    );
  } finally {
    await rm(fixtureRoot, { recursive: true, force: true });
  }
});

test("format-check rejects whitespace already committed to a clean tree", async () => {
  const fixtureRoot = await createCliFixture("legivum-committed-whitespace-");

  try {
    await writeFile(
      path.join(fixtureRoot, "committed-whitespace.md"),
      "trailing whitespace \n",
    );
    commitFixture(fixtureRoot, "Commit whitespace fixture");

    const result = spawnSync(
      process.execPath,
      ["scripts/legivum.mjs", "format-check"],
      {
        cwd: fixtureRoot,
        encoding: "utf8",
      },
    );

    assert.equal(result.status, EXIT_CODES.verification);
    assert.match(result.stdout, /Verification status: failed/);
    const artifact = await readSingleArtifact(fixtureRoot);
    const summary = JSON.parse(artifact.raw);
    assert.equal(summary.status, "failed");
    assert.equal(
      summary.steps.some(
        (step) =>
          step.name === "git-full-tree-diff-check" && step.status === "failed",
      ),
      true,
    );
  } finally {
    await rm(fixtureRoot, { recursive: true, force: true });
  }
});

test("format-check rejects whitespace staged in the index", async () => {
  const fixtureRoot = await createCliFixture("legivum-staged-whitespace-");

  try {
    commitFixture(fixtureRoot, "Commit clean fixture");
    await writeFile(
      path.join(fixtureRoot, "staged-whitespace.md"),
      "staged trailing whitespace \n",
    );
    runFixtureCommand("git", ["add", "staged-whitespace.md"], fixtureRoot);

    const result = spawnSync(
      process.execPath,
      ["scripts/legivum.mjs", "format-check"],
      {
        cwd: fixtureRoot,
        encoding: "utf8",
      },
    );

    assert.equal(result.status, EXIT_CODES.verification);
    const artifact = await readSingleArtifact(fixtureRoot);
    const summary = JSON.parse(artifact.raw);
    assert.equal(
      summary.steps.some(
        (step) =>
          step.name === "git-index-diff-check" && step.status === "failed",
      ),
      true,
    );
  } finally {
    await rm(fixtureRoot, { recursive: true, force: true });
  }
});

test("version mismatch artifacts do not contain captured command output", async () => {
  const fixtureRoot = await createCliFixture("legivum-version-output-");
  const toolRoot = await mkdtemp(path.join(tmpdir(), "legivum-version-tools-"));
  const sensitiveOutput = "sensitive-shim-output /private/local/path";

  try {
    await writeFile(
      path.join(fixtureRoot, "global.json"),
      `${JSON.stringify(
        {
          sdk: {
            version: "10.0.110",
          },
        },
        null,
        2,
      )}\n`,
    );
    commitFixture(fixtureRoot, "Commit version fixture");

    const dotnetPath = path.join(toolRoot, "dotnet");
    const corepackPath = path.join(toolRoot, "corepack");
    await writeFile(
      dotnetPath,
      `#!/bin/sh\nprintf '%s\\n' '${sensitiveOutput}'\n`,
    );
    await writeFile(corepackPath, "#!/bin/sh\nprintf '%s\\n' '11.17.0'\n");
    await chmod(dotnetPath, 0o755);
    await chmod(corepackPath, 0o755);

    const result = spawnSync(
      process.execPath,
      ["scripts/legivum.mjs", "bootstrap"],
      {
        cwd: fixtureRoot,
        encoding: "utf8",
        env: {
          ...process.env,
          PATH: `${toolRoot}${path.delimiter}${process.env.PATH}`,
        },
      },
    );

    assert.equal(result.status, EXIT_CODES.tooling);
    const artifact = await readSingleArtifact(fixtureRoot);
    assert.equal(artifact.raw.includes(sensitiveOutput), false);
    assert.equal(artifact.raw.includes("/private/local/path"), false);
    const summary = JSON.parse(artifact.raw);
    assert.equal(summary.status, "failed");
    assert.equal(
      summary.steps.find((step) => step.name === "dotnet-version")?.reason,
      "Required dotnet version does not match the repository pin.",
    );
  } finally {
    await rm(fixtureRoot, { recursive: true, force: true });
    await rm(toolRoot, { recursive: true, force: true });
  }
});

test("the documented toolchain matches the declared roll-forward policy", async () => {
  // The existing gates only check that the documented token is accepted. That
  // stays green if global.json is tightened to `disable` while CONTRIBUTING keeps
  // advertising a feature band, so the policy itself must be asserted too.
  const globalConfiguration = JSON.parse(
    await readFile(path.join(repositoryRoot, "global.json"), "utf8"),
  );
  const guide = await readFile(
    path.join(repositoryRoot, "CONTRIBUTING.md"),
    "utf8",
  );
  const policy = globalConfiguration.sdk.rollForward ?? "latestPatch";
  const advertisesBand = /feature band/i.test(guide);

  if (policy === "latestPatch") {
    assert.equal(
      advertisesBand,
      true,
      "global.json rolls forward within the feature band, so CONTRIBUTING must document a band rather than a single patch",
    );
  } else {
    assert.equal(
      advertisesBand,
      false,
      `global.json pins rollForward: ${policy}, so CONTRIBUTING must not advertise a feature band`,
    );
  }
});

test("every quality gate the runner delegates to stays declared", async () => {
  // A configured package script that is later deleted degrades to a benign skip
  // inside a multi-step command, which aggregateStatus reports as passed. Pin
  // the expected surface so a disappearing gate is a visible failure.
  const packageManifest = JSON.parse(
    await readFile(path.join(repositoryRoot, "package.json"), "utf8"),
  );
  const expected = [
    "build",
    "format",
    "format:check",
    "lint",
    "test:architecture",
    "test:contract",
    "test:deployment",
    "test:e2e",
    "test:fast",
    "test:migration",
    "test:performance:smoke",
    "test:security",
    "test:tooling",
    "typecheck",
  ];

  const configured = Object.keys(packageManifest.scripts ?? {});
  const missing = expected.filter((name) => !configured.includes(name));
  assert.deepEqual(
    missing,
    [],
    `these package scripts back canonical gates and must stay configured: ${missing.join(", ")}`,
  );
});

test("M1 identity manifest requires the password performance smoke", async () => {
  const manifest = JSON.parse(
    await readFile(
      path.join(repositoryRoot, ".legivum", "verification", "M1-IA-001.json"),
      "utf8",
    ),
  );

  const validated = validateManifest(manifest, "M1-IA-001");
  assert.deepEqual(validated.allowSkippedCommands, []);
  assert.ok(validated.requiredCommands.includes("test-performance-smoke"));
  assert.ok(
    validated.requiredCommands.indexOf("test-performance-smoke") <
      validated.requiredCommands.indexOf("build-production"),
  );
});

test("bootstrap can be a required verification command", () => {
  // The M0-OPS-001 step 7B major finding escaped every gate because bootstrap
  // sat outside the verifiable command surface, so a broken toolchain pin could
  // not fail verify-work-item. It must be expressible in a manifest.
  const manifest = validateManifest(
    {
      schemaVersion: 1,
      workItemId: "M0-CI-001",
      requiredCommands: ["bootstrap", "test-fast"],
      allowSkippedCommands: [],
    },
    "M0-CI-001",
  );

  assert.ok(manifest.requiredCommands.includes("bootstrap"));
});

test("mutating and recursive commands stay out of manifests", () => {
  // format rewrites the tree and verify/verify-work-item would recurse, so they
  // must never become verification gates even though bootstrap now can.
  for (const command of ["format", "ci-scope", "verify", "verify-work-item"]) {
    assert.throws(
      () =>
        validateManifest(
          {
            schemaVersion: 1,
            workItemId: "M0-CI-001",
            requiredCommands: [command],
            allowSkippedCommands: [],
          },
          "M0-CI-001",
        ),
      /not an allowed verification command/,
      `${command} must not be usable as a verification gate`,
    );
  }
});

const pinnedSdk = Object.freeze({
  version: "10.0.100",
  rollForward: "latestPatch",
  allowPrerelease: false,
});

test("latestPatch accepts a newer patch inside the pinned feature band", () => {
  for (const actual of ["10.0.100", "10.0.109", "10.0.110", "10.0.199"]) {
    assert.equal(
      evaluateSdkVersion(actual, pinnedSdk).accepted,
      true,
      `${actual} must satisfy the pinned feature band`,
    );
  }
});

test("latestPatch rejects a different feature band", () => {
  for (const actual of ["10.0.301", "10.0.200", "10.1.100", "11.0.100"]) {
    assert.equal(
      evaluateSdkVersion(actual, pinnedSdk).accepted,
      false,
      `${actual} must not satisfy the pinned feature band`,
    );
  }
});

test("latestPatch rejects a patch below the pinned floor", () => {
  const result = evaluateSdkVersion("10.0.099", {
    ...pinnedSdk,
    version: "10.0.105",
  });
  assert.equal(result.accepted, false);
});

test("prerelease acceptance follows allowPrerelease", () => {
  assert.equal(
    evaluateSdkVersion("10.0.110-preview.1", pinnedSdk).accepted,
    false,
  );
  assert.equal(
    evaluateSdkVersion("10.0.110-preview.1", {
      ...pinnedSdk,
      allowPrerelease: true,
    }).accepted,
    true,
  );
});

test("disable requires an exact version match", () => {
  const disabled = { version: "10.0.110", rollForward: "disable" };
  assert.equal(evaluateSdkVersion("10.0.110", disabled).accepted, true);
  assert.equal(evaluateSdkVersion("10.0.109", disabled).accepted, false);
});

test("unparsable version output is rejected without echoing it", () => {
  const result = evaluateSdkVersion(
    "sensitive-shim-output /private/local/path",
    pinnedSdk,
  );
  assert.equal(result.accepted, false);
  assert.equal(result.reason.includes("sensitive-shim-output"), false);
  assert.equal(result.reason.includes("/private/local/path"), false);
});

test("an unsupported rollForward policy fails closed", () => {
  const result = evaluateSdkVersion("10.0.109", {
    version: "10.0.100",
    rollForward: "latestMajor",
  });
  assert.equal(result.accepted, false);
});

test("the documented toolchain satisfies the repository SDK pin", async () => {
  const globalConfiguration = JSON.parse(
    await readFile(path.join(repositoryRoot, "global.json"), "utf8"),
  );
  const guide = await readFile(
    path.join(repositoryRoot, "CONTRIBUTING.md"),
    "utf8",
  );
  const documented = /^- \.NET SDK `([^`]+)`/m.exec(guide);

  assert.ok(
    documented,
    "CONTRIBUTING must document the required .NET SDK version",
  );
  const result = evaluateSdkVersion(documented[1], globalConfiguration.sdk);
  assert.equal(
    result.accepted,
    true,
    `CONTRIBUTING documents ${documented[1]}, which global.json rejects`,
  );
});

test("the pinned build image satisfies the repository SDK pin", async () => {
  const globalConfiguration = JSON.parse(
    await readFile(path.join(repositoryRoot, "global.json"), "utf8"),
  );
  const dockerfile = await readFile(
    path.join(repositoryRoot, "Dockerfile"),
    "utf8",
  );
  const imageVersion = /mcr\.microsoft\.com\/dotnet\/sdk:(\d+\.\d+\.\d+)/.exec(
    dockerfile,
  );

  assert.ok(imageVersion, "Dockerfile must pin an explicit SDK image version");
  const result = evaluateSdkVersion(imageVersion[1], globalConfiguration.sdk);
  assert.equal(
    result.accepted,
    true,
    `Dockerfile builds with ${imageVersion[1]}, which global.json rejects`,
  );
});
