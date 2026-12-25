import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import {
  readFile,
  readdir,
  mkdtemp,
  mkdir,
  rm,
  writeFile,
} from "node:fs/promises";
import { tmpdir } from "node:os";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";

import {
  DeploymentContractError,
  runBoundedProcess,
} from "../deployment/contract.mjs";
import {
  createWorkflowJsonArguments,
  createWorkflowLintArguments,
} from "../deployment/security.mjs";
import {
  AGGREGATE_SCRIPT,
  evaluateAggregateJob,
  evaluateCanonicalWorkflow,
  evaluateManifestCorrespondence,
  evaluateToolchainDerivation,
  evaluateWorkflowCollection,
  evaluateWorkflowPolicy,
  isOrchestrationJob,
} from "../deployment/workflow.mjs";

const repositoryRoot = path.resolve(
  path.dirname(fileURLToPath(import.meta.url)),
  "..",
  "..",
);
const workflowsDir = path.join(repositoryRoot, ".github", "workflows");
const workflowPath = ".github/workflows/ci.yml";
const releasePath = ".github/workflows/release.yml";

const manifest = JSON.parse(
  await readFile(
    path.join(repositoryRoot, ".legivum", "verification", "M0-CI-001.json"),
    "utf8",
  ),
);
const globalJson = JSON.parse(
  await readFile(path.join(repositoryRoot, "global.json"), "utf8"),
);
const packageManifest = JSON.parse(
  await readFile(path.join(repositoryRoot, "package.json"), "utf8"),
);
const restatedVersions = [
  globalJson.sdk.version,
  packageManifest.engines.node,
  packageManifest.engines.pnpm,
];

const release = await parseWithRealYq(repositoryRoot, releasePath);

function pipeline(document, more = [[releasePath, release]]) {
  return evaluateWorkflowCollection(
    new Map([
      [workflowPath, structuredClone(document)],
      ...structuredClone(more),
    ]),
    { manifest, restatedVersions },
  );
}

function scannerUser() {
  return typeof process.getuid === "function"
    ? `${process.getuid()}:${process.getgid()}`
    : undefined;
}

async function parseWithRealYq(workspaceDir, relativePath) {
  const result = await runBoundedProcess(
    "docker",
    createWorkflowJsonArguments({
      containerName: `legivum-yq-test-${process.pid}-${Date.now()}`,
      workspaceDir,
      workflowFile: relativePath,
      user: scannerUser(),
    }),
    { timeoutMs: 60_000 },
  );
  assert.equal(
    result.exitCode,
    0,
    "the pinned yq parser must accept the fixture",
  );
  return JSON.parse(result.stdout);
}

test("the real ci workflow passes the exact collection policy after pinned-yq parsing", async () => {
  const document = await parseWithRealYq(repositoryRoot, workflowPath);
  assert.deepEqual(pipeline(document), { ok: true, violations: [] });
});

test("events are exactly unfiltered pull_request and merge_group", async () => {
  const document = await parseWithRealYq(repositoryRoot, workflowPath);
  document.on.pull_request = { paths: ["docs/**"] };
  let result = evaluateWorkflowPolicy(document, { fileName: "ci.yml" });
  assert.equal(result.ok, false);
  assert.ok(result.violations.some((violation) => violation.includes("paths")));

  document.on.pull_request = { "paths-ignore": ["src/**"] };
  result = evaluateWorkflowPolicy(document, { fileName: "ci.yml" });
  assert.ok(
    result.violations.some((violation) => violation.includes("paths-ignore")),
  );

  document.on = { pull_request_target: null };
  result = evaluateWorkflowPolicy(document, { fileName: "ci.yml" });
  assert.equal(result.ok, false);
});

test("permissions, environment, concurrency and top-level fields use exact allowlists", async () => {
  const document = await parseWithRealYq(repositoryRoot, workflowPath);
  document.permissions = { contents: "write" };
  document.env.BASH_ENV = "/tmp/attacker";
  document.defaults = { run: { shell: "python" } };
  document.concurrency["cancel-in-progress"] = false;
  const result = evaluateWorkflowPolicy(document, { fileName: "ci.yml" });
  assert.equal(result.ok, false);
  for (const expected of ["permissions", "env", "defaults", "concurrency"]) {
    assert.ok(
      result.violations.some((violation) => violation.includes(expected)),
    );
  }
});

test("only exact approved actions and inputs are accepted", async () => {
  const document = await parseWithRealYq(repositoryRoot, workflowPath);
  document.jobs.static.steps[0] = {
    uses: `attacker/action@${"a".repeat(40)}`,
  };
  let result = evaluateWorkflowPolicy(document, { fileName: "ci.yml" });
  assert.ok(
    result.violations.some((violation) =>
      violation.includes("approved action"),
    ),
  );

  document.jobs.static.steps[0] = {
    uses: "actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1",
    with: { "persist-credentials": true },
  };
  result = evaluateWorkflowPolicy(document, { fileName: "ci.yml" });
  assert.ok(
    result.violations.some((violation) => violation.includes("inputs")),
  );
});

test("canonical run commands are whole-string identities", async () => {
  const document = await parseWithRealYq(repositoryRoot, workflowPath);
  const runStep = document.jobs.static.steps.find(
    (step) => step.run === "./scripts/legivum lint",
  );
  runStep.run = "./scripts/legivum lint && echo bypass";
  const result = evaluateWorkflowPolicy(document, { fileName: "ci.yml" });
  assert.ok(
    result.violations.some((violation) =>
      violation.includes("exact approved command"),
    ),
  );
});

test("the canonical workflow fixes gate identity, timeout and ordered step shape", async () => {
  const document = await parseWithRealYq(repositoryRoot, workflowPath);
  assert.deepEqual(evaluateCanonicalWorkflow(document), {
    ok: true,
    violations: [],
  });
  document.jobs.static.steps.reverse();
  const result = evaluateCanonicalWorkflow(document);
  assert.equal(result.ok, false);
  assert.ok(
    result.violations.some((violation) => violation.includes("static")),
  );
});

test("the aggregate job is an exact contract rather than a substring search", async () => {
  const document = await parseWithRealYq(repositoryRoot, workflowPath);
  assert.deepEqual(evaluateAggregateJob(document), {
    ok: true,
    violations: [],
  });
  document.jobs.required.if = "${{ always() && false }}";
  document.jobs.required.steps[0].run =
    "# needs.*.result success exit 1\nexit 0";
  const result = evaluateAggregateJob(document);
  assert.equal(result.ok, false);
  assert.ok(
    result.violations.some((violation) => violation.includes("exact if")),
  );
  assert.ok(
    result.violations.some((violation) =>
      violation.includes("exact aggregate step"),
    ),
  );
});

test("a server gate may be left out only by the exact scope condition", async () => {
  const mutations = {
    "always out": (jobs) => {
      jobs.integration.if = "${{ false }}";
    },
    "no scope": (jobs) => {
      delete jobs.deployment.needs;
    },
    "another gate conditional": (jobs) => {
      jobs.security.needs = "scope";
      jobs.security.if = jobs.integration.if;
    },
    "constant output": (jobs) => {
      jobs.scope.outputs.server = "false";
    },
    "other scope step": (jobs) => {
      jobs.scope.steps[2].run = 'echo "server=false" >> "$GITHUB_OUTPUT"';
    },
    "missing shard": (jobs) => {
      jobs["e2e-2"].steps.at(-1).run = "./scripts/legivum test-e2e 1/2";
    },
    "unwatched gate": (jobs) => {
      jobs.required.needs = jobs.required.needs.filter(
        (name) => name !== "deployment",
      );
    },
    "server gate not judged": (jobs) => {
      jobs.required.steps[0].env.SERVER_RESULTS =
        "${{ needs.integration.result }}";
    },
  };
  const original = await parseWithRealYq(repositoryRoot, workflowPath);
  for (const [name, mutate] of Object.entries(mutations)) {
    const document = structuredClone(original);
    mutate(document.jobs);
    assert.equal(pipeline(document).ok, false, name);
  }
});

test("the aggregate accepts a skipped server gate only when it was left out", () => {
  const run = (scope, gates, server) =>
    spawnSync("bash", ["-e", "-c", AGGREGATE_SCRIPT], {
      env: {
        PATH: process.env.PATH,
        SERVER_SCOPE: scope,
        GATE_RESULTS: gates,
        SERVER_RESULTS: server,
      },
    }).status;
  const green = "success success";
  assert.equal(run("true", green, green), 0);
  assert.equal(run("false", green, "skipped skipped"), 0);
  for (const [scope, gates, server] of [
    ["true", green, "success skipped"],
    ["true", green, "skipped skipped"],
    ["true", green, "success failure"],
    ["true", green, "cancelled success"],
    ["false", green, "skipped failure"],
    ["false", "success skipped", "skipped skipped"],
    ["false", "success failure", "skipped skipped"],
    ["false", "cancelled success", "skipped skipped"],
    ["", "failure success", "skipped skipped"],
    ["", green, "skipped skipped"],
    ["FALSE", green, "skipped skipped"],
  ]) {
    assert.equal(run(scope, gates, server), 1, `${scope}|${gates}|${server}`);
  }
});

test("manifest correspondence counts only effective exact run steps", async () => {
  const document = await parseWithRealYq(repositoryRoot, workflowPath);
  assert.deepEqual(evaluateManifestCorrespondence(document, manifest), {
    ok: true,
    violations: [],
  });
  const securityStep = document.jobs.security.steps.find(
    (step) => step.run === "./scripts/legivum test-security",
  );
  securityStep["continue-on-error"] = true;
  const result = evaluateManifestCorrespondence(document, manifest);
  assert.equal(result.ok, false);
  assert.ok(
    result.violations.some((violation) => violation.includes("test-security")),
  );

  const incompleteManifest = {
    ...manifest,
    requiredCommands: manifest.requiredCommands.filter(
      (command) => command !== "test-security",
    ),
  };
  const incompleteResult = evaluateManifestCorrespondence(
    await parseWithRealYq(repositoryRoot, workflowPath),
    incompleteManifest,
  );
  assert.equal(incompleteResult.ok, false);
  assert.ok(
    incompleteResult.violations.some((violation) =>
      violation.includes("test-security"),
    ),
  );
});

test("toolchain versions are derived from repository pins", async () => {
  const document = await parseWithRealYq(repositoryRoot, workflowPath);
  assert.deepEqual(
    evaluateToolchainDerivation(document, { restatedVersions }),
    {
      ok: true,
      violations: [],
    },
  );
  document.jobs.static.steps.push({ run: `echo ${restatedVersions[0]}` });
  assert.equal(
    evaluateToolchainDerivation(document, { restatedVersions }).ok,
    false,
  );
});

test("only ci.yml and release.yml are approved workflow execution surfaces", async () => {
  const document = await parseWithRealYq(repositoryRoot, workflowPath);
  for (const more of [
    [],
    [
      [releasePath, release],
      [".github/workflows/other.yml", document],
    ],
  ]) {
    const result = pipeline(document, more);
    assert.equal(result.ok, false);
    assert.ok(
      result.violations.some((violation) => violation.includes("only")),
    );
  }
  assert.equal(isOrchestrationJob("release.yml", "required"), false);
  assert.equal(isOrchestrationJob("ci.yml", "required"), true);
});

test("the release workflow cannot gain a trigger, a permission or a step unnoticed", async () => {
  const document = await parseWithRealYq(repositoryRoot, workflowPath);
  for (const change of [
    (one) => (one.on.pull_request_target = null),
    (one) => (one.on.push.branches = ["main"]),
    (one) => (one.permissions.contents = "write"),
    (one) => (one.jobs.image.permissions["id-token"] = "write"),
    (one) => delete one.jobs.android.environment,
    (one) =>
      (one.jobs.image.steps[1].env.KEY =
        "${{ secrets.ANDROID_KEYSTORE_BASE64 }}"),
    (one) => one.jobs.draft.steps.push({ run: "true" }),
    (one) => (one.jobs.image.steps[0].uses = "actions/checkout@v7"),
  ]) {
    const changed = structuredClone(release);
    change(changed);
    const result = pipeline(document, [[releasePath, changed]]);
    assert.deepEqual(result.violations, [
      "release.yml must match its exact contract",
    ]);
  }
});

test("review adversarial YAML passes grammar but fails the real pinned-yq policy pipeline", async () => {
  const root = await mkdtemp(path.join(tmpdir(), "legivum-workflow-review4-"));
  try {
    const relativePath = ".github/workflows/ci.yml";
    const destination = path.join(root, relativePath);
    await mkdir(path.dirname(destination), { recursive: true });
    let raw = await readFile(path.join(repositoryRoot, relativePath), "utf8");
    raw = raw
      .replace("pull_request:\n", "pull_request:\n    paths: ['src/**']\n")
      .replace("if: ${{ always() }}", "if: ${{ always() && false }}")
      .replace(
        "      - run: ./scripts/legivum lint",
        "      - run: ./scripts/legivum lint\n        if: false",
      )
      .replace(
        "      - run: ./scripts/legivum test-security",
        "      - run: ./scripts/legivum test-security\n        continue-on-error: true",
      )
      .replace("jobs:\n", "defaults:\n  run:\n    shell: python\n\njobs:\n")
      .replace(
        "  static:\n",
        "  reusable:\n    uses: attacker/example/.github/workflows/ci.yml@main\n    secrets: inherit\n\n  sandbox:\n    name: sandbox\n    permissions:\n      contents: read\n    runs-on: ubuntu-latest\n    timeout-minutes: 5\n    env:\n      BASH_ENV: /tmp/attacker\n    container: attacker/image:latest\n    services:\n      helper:\n        image: attacker/service:latest\n    steps:\n      - uses: attacker/action@aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\n\n  static:\n",
      );
    await writeFile(destination, raw, "utf8");

    const lint = await runBoundedProcess(
      "docker",
      createWorkflowLintArguments({
        containerName: `legivum-actionlint-test-${process.pid}-${Date.now()}`,
        workspaceDir: root,
        workflowFiles: [relativePath],
        user: scannerUser(),
      }),
      { timeoutMs: 60_000 },
    );
    assert.equal(
      lint.exitCode,
      0,
      "the adversarial fixture must be valid Actions YAML",
    );

    const document = await parseWithRealYq(root, relativePath);
    const result = pipeline(document);
    assert.equal(result.ok, false);
    for (const expected of [
      "paths",
      "defaults",
      "reusable workflow",
      "env",
      "container",
      "services",
      "approved action",
      "step if",
      "continue-on-error",
      "exact if",
    ]) {
      assert.ok(
        result.violations.some((violation) => violation.includes(expected)),
        `expected real pipeline violation containing ${JSON.stringify(expected)}`,
      );
    }
  } finally {
    await rm(root, { recursive: true, force: true });
  }
});

test("the workflow JSON parser runs sandboxed and pinned", () => {
  const args = createWorkflowJsonArguments({
    containerName: "legivum-yq-abc123",
    workspaceDir: "/tmp/legivum-workspace",
    workflowFile: workflowPath,
    user: "1001:1001",
  });
  assert.ok(args.includes("--network") && args.includes("none"));
  assert.ok(args.includes("--read-only"));
  assert.ok(args.includes("/tmp/legivum-workspace:/repo:ro"));
  assert.ok(args.includes("--user") && args.includes("1001:1001"));
  assert.equal(
    args.some((value) => value.includes("docker.sock")),
    false,
  );

  for (const invalid of [
    {
      containerName: "bad name",
      workspaceDir: "/tmp/x",
      workflowFile: workflowPath,
    },
    {
      containerName: "legivum-yq",
      workspaceDir: "relative",
      workflowFile: workflowPath,
    },
    {
      containerName: "legivum-yq",
      workspaceDir: "/tmp/x",
      workflowFile: "../../etc/passwd",
    },
  ]) {
    assert.throws(
      () => createWorkflowJsonArguments(invalid),
      DeploymentContractError,
    );
  }
});

test("the audited workflow and manifest exist", async () => {
  const entries = await readdir(workflowsDir);
  assert.deepEqual(entries.filter((entry) => /\.ya?ml$/.test(entry)).sort(), [
    "ci.yml",
    "release.yml",
  ]);
  assert.equal(manifest.workItemId, "M0-CI-001");
  assert.ok(manifest.requiredCommands.length > 0);
});
