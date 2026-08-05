import test from "node:test";
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";

// The CI workflow is a merge gate, so its contract is asserted here rather than
// trusted to review. GitHub itself is the authoritative parser; these checks are
// the fast pre-flight, and the work item additionally requires live evidence
// from a real pull request that `ci / required` goes red, green and never
// disappears. Assertions are deliberately line-oriented: the repository ships no
// YAML parser, and adding one would touch the lockfile that feeds the production
// image and the security inventory.

const repositoryRoot = path.resolve(
  path.dirname(fileURLToPath(import.meta.url)),
  "..",
  "..",
);
const workflowPath = path.join(repositoryRoot, ".github", "workflows", "ci.yml");

const AGGREGATE_JOB = "required";
const REQUIRED_EVENTS = ["pull_request", "merge_group"];

async function readWorkflow() {
  return readFile(workflowPath, "utf8");
}

function lines(workflow) {
  return workflow.split(/\r?\n/);
}

// Strips comments so a commented-out example can never satisfy an assertion.
function significantLines(workflow) {
  return lines(workflow).filter((line) => !/^\s*#/.test(line));
}

// Job keys are the two-space-indented mapping keys under `jobs:`.
function jobNames(workflow) {
  const all = significantLines(workflow);
  const start = all.findIndex((line) => /^jobs:\s*$/.test(line));
  if (start === -1) {
    return [];
  }
  const names = [];
  for (const line of all.slice(start + 1)) {
    if (/^\S/.test(line)) {
      break;
    }
    const match = /^ {2}([A-Za-z0-9_-]+):\s*$/.exec(line);
    if (match) {
      names.push(match[1]);
    }
  }
  return names;
}

function jobBlock(workflow, name) {
  const all = significantLines(workflow);
  const start = all.findIndex((line) =>
    new RegExp(`^ {2}${name}:\\s*$`).test(line),
  );
  assert.notEqual(start, -1, `workflow must define a ${name} job`);
  const body = [];
  for (const line of all.slice(start + 1)) {
    if (/^ {0,2}\S/.test(line)) {
      break;
    }
    body.push(line);
  }
  return body.join("\n");
}

test("the CI workflow exists and is named ci", async () => {
  const workflow = await readWorkflow();
  assert.match(
    workflow,
    /^name:\s*ci\s*$/m,
    "workflow name must be exactly `ci` so the check reports as `ci / required`",
  );
});

test("CI runs on pull request and merge queue events", async () => {
  const workflow = await readWorkflow();
  for (const event of REQUIRED_EVENTS) {
    assert.match(
      workflow,
      new RegExp(`^ {2}${event}:`, "m"),
      `D-117 requires CI to run on ${event}`,
    );
  }
});

test("CI never runs in the privileged pull_request_target context", async () => {
  const workflow = await readWorkflow();
  assert.equal(
    /pull_request_target/.test(significantLines(workflow).join("\n")),
    false,
    "pull_request_target would expose secrets to untrusted fork content",
  );
});

test("the workflow token is read-only", async () => {
  const workflow = await readWorkflow();
  assert.match(
    workflow,
    /^permissions:\s*$/m,
    "workflow must declare a top-level permissions block",
  );
  const granted = significantLines(workflow)
    .filter((line) => /^\s{2,}[a-z-]+:\s*(read|write|none)\s*$/.test(line))
    .map((line) => line.trim());
  const writes = granted.filter((entry) => /:\s*write$/.test(entry));
  assert.deepEqual(
    writes,
    [],
    `no job may request write scope by default; found ${writes.join(", ")}`,
  );
});

test("every action reference is pinned to a commit SHA", async () => {
  const workflow = await readWorkflow();
  const uses = significantLines(workflow)
    .map((line) => /^\s*-?\s*uses:\s*(\S+)/.exec(line))
    .filter((match) => match !== null)
    .map((match) => match[1]);

  assert.ok(uses.length > 0, "workflow must reference at least one action");
  const floating = uses.filter((reference) => {
    const at = reference.lastIndexOf("@");
    return at === -1 || !/^[0-9a-f]{40}$/.test(reference.slice(at + 1));
  });
  assert.deepEqual(
    floating,
    [],
    `actions must be pinned to a 40-character commit SHA; found ${floating.join(", ")}`,
  );
});

test("the aggregate required job always reports a result", async () => {
  const workflow = await readWorkflow();
  const block = jobBlock(workflow, AGGREGATE_JOB);
  assert.match(
    block,
    /if:\s*\$\{\{\s*always\(\)\s*\}\}/,
    "the required job must use if: ${{ always() }} so a skip or cancel cannot make the check vanish",
  );
});

test("the required job depends on every other job", async () => {
  const workflow = await readWorkflow();
  const names = jobNames(workflow);
  assert.ok(
    names.includes(AGGREGATE_JOB),
    `workflow must define the ${AGGREGATE_JOB} aggregate job`,
  );
  const gates = names.filter((name) => name !== AGGREGATE_JOB);
  assert.ok(gates.length > 0, "workflow must define at least one gate job");

  const block = jobBlock(workflow, AGGREGATE_JOB);
  const needs = /needs:\s*\[([^\]]*)\]/.exec(block);
  assert.ok(needs, "the required job must declare a needs list");
  const declared = needs[1]
    .split(",")
    .map((entry) => entry.trim())
    .filter((entry) => entry.length > 0);

  const missing = gates.filter((name) => !declared.includes(name));
  assert.deepEqual(
    missing,
    [],
    `the required job must depend on every gate job; missing ${missing.join(", ")}`,
  );
});

test("the required job fails unless every dependency succeeded", async () => {
  const workflow = await readWorkflow();
  const block = jobBlock(workflow, AGGREGATE_JOB);
  // Treat anything other than an all-success result as a failure. Checking only
  // for 'failure' would let a skipped or cancelled gate report green.
  assert.match(
    block,
    /needs\.\*\.result/,
    "the required job must evaluate the aggregated needs results",
  );
  assert.match(
    block,
    /'success'/,
    "the required job must assert that every dependency succeeded",
  );
  assert.match(
    block,
    /exit 1/,
    "the required job must exit non-zero when the aggregate result is not success",
  );
});

test("CI only invokes the canonical command surface", async () => {
  const workflow = await readWorkflow();
  const runLines = significantLines(workflow)
    .map((line) => /^\s*-?\s*run:\s*(.+)$/.exec(line))
    .filter((match) => match !== null)
    .map((match) => match[1].trim())
    .filter((command) => command !== "|" && command !== ">");

  assert.ok(runLines.length > 0, "workflow must run at least one command");

  // Provisioning is not a quality gate. Browser binaries cannot come from the
  // canonical surface, so a narrow explicit pattern is permitted; anything that
  // does not match is a silent divergence and fails here. An optional browser
  // argument is allowed so a job can install only what it actually needs.
  const SETUP_ALLOWLIST = [
    /^corepack pnpm --filter @legivum\/web exec playwright install --with-deps( [a-z]+)?$/,
  ];

  const nonCanonical = runLines.filter(
    (command) =>
      !command.startsWith("./scripts/legivum ") &&
      !SETUP_ALLOWLIST.some((allowed) => allowed.test(command)),
  );
  assert.deepEqual(
    nonCanonical,
    [],
    `CI must call ./scripts/legivum rather than reimplementing gates; found ${nonCanonical.join(" | ")}`,
  );
});

test("CI never reimplements a gate outside the canonical surface", async () => {
  const workflow = await readWorkflow();
  // Belt and braces for the allowlist above: even an allowlisted or multi-line
  // step must never invoke a build, test or scan tool directly, because that is
  // exactly how CI drifts from `./scripts/legivum`.
  const forbidden =
    /(^|[\s|&;(])(dotnet|vitest|eslint|prettier|tsc|trivy|docker)\s/;
  const offenders = significantLines(workflow)
    .filter((line) => !/^\s*(#|uses:|name:)/.test(line.trim()))
    .filter((line) => forbidden.test(line))
    .map((line) => line.trim());

  assert.deepEqual(
    offenders,
    [],
    `gates must run through ./scripts/legivum; found direct tool invocation: ${offenders.join(" | ")}`,
  );
});

test("CI derives the toolchain from the repository pins", async () => {
  const workflow = await readWorkflow();
  const globalJson = JSON.parse(
    await readFile(path.join(repositoryRoot, "global.json"), "utf8"),
  );
  const packageManifest = JSON.parse(
    await readFile(path.join(repositoryRoot, "package.json"), "utf8"),
  );

  // Restating a pinned version in the workflow is how CI silently drifts from
  // the repository contract, so the literal versions must not appear at all.
  for (const pinned of [
    globalJson.sdk.version,
    packageManifest.engines.node,
    packageManifest.engines.pnpm,
  ]) {
    assert.equal(
      significantLines(workflow).some((line) => line.includes(pinned)),
      false,
      `workflow must not restate the pinned version ${pinned}; derive it from the repository instead`,
    );
  }

  assert.match(
    workflow,
    /global-json-file:\s*global\.json/,
    "the .NET SDK must be resolved from global.json",
  );
  assert.match(
    workflow,
    /node-version-file:\s*\.node-version/,
    "Node must be resolved from .node-version",
  );
});
