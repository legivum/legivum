import test from "node:test";
import assert from "node:assert/strict";
import { readFile, readdir } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";

// The CI workflow is a merge gate, so its contract is asserted here rather than
// trusted to review. GitHub itself is the authoritative parser; these checks are
// the fast pre-flight, and the work item additionally requires live evidence
// from a real pull request that `ci / required` goes red, green and never
// disappears. Assertions are deliberately line-oriented: the repository ships no
// YAML parser, and adding one would touch the lockfile that feeds the production
// image and the security inventory.
//
// A prior review found that scoping every assertion to the single ci.yml path
// let a second, hostile workflow file escape every check untouched, and that
// nothing verified CI actually invokes every gate the manifest requires. Every
// security-relevant assertion below iterates every file under
// .github/workflows/, and a dedicated test cross-references the manifest.

const repositoryRoot = path.resolve(
  path.dirname(fileURLToPath(import.meta.url)),
  "..",
  "..",
);
const workflowsDir = path.join(repositoryRoot, ".github", "workflows");
const ciWorkflowPath = path.join(workflowsDir, "ci.yml");

const AGGREGATE_JOB = "required";
const REQUIRED_EVENTS = ["pull_request", "merge_group"];
// The aggregate job only evaluates ${{ needs.*.result }} in shell; it runs no
// gate of its own and is exempt from the canonical-surface requirement.
const ORCHESTRATION_JOBS = new Set([AGGREGATE_JOB]);

async function listWorkflowFiles() {
  const entries = await readdir(workflowsDir);
  return entries
    .filter((entry) => /\.ya?ml$/.test(entry))
    .sort()
    .map((entry) => path.join(workflowsDir, entry));
}

async function readCiWorkflow() {
  return readFile(ciWorkflowPath, "utf8");
}

function lines(workflow) {
  return workflow.split(/\r?\n/);
}

// Strips full-comment lines and trailing inline comments, so neither a
// commented-out example nor a trailing "# note" on a real line can ever
// satisfy — or hide from — an assertion. Safe for this repository's workflow
// content, which never carries a literal "#" inside a quoted value.
function significantLines(workflow) {
  return lines(workflow)
    .filter((line) => !/^\s*#/.test(line))
    .map((line) => line.replace(/\s+#.*$/, ""));
}

// Job keys are the two-space-indented mapping keys directly under `jobs:`.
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

// Splits a workflow into { name, lines } records, one per top-level job, each
// carrying that job's raw (still-indented) significant lines. Used wherever an
// assertion must know which job a line belongs to, rather than scanning the
// whole file flatly.
function parseJobs(workflow) {
  const all = significantLines(workflow);
  const start = all.findIndex((line) => /^jobs:\s*$/.test(line));
  if (start === -1) {
    return [];
  }
  const jobs = [];
  let current = null;
  for (const line of all.slice(start + 1)) {
    if (/^\S/.test(line)) {
      break;
    }
    const match = /^ {2}([A-Za-z0-9_-]+):\s*$/.exec(line);
    if (match) {
      current = { name: match[1], lines: [] };
      jobs.push(current);
      continue;
    }
    if (current) {
      current.lines.push(line);
    }
  }
  return jobs;
}

// Extracts every `run:` step's literal shell content as an array of command
// lines, handling both inline (`run: cmd`) and block-scalar (`run: |`) forms.
// A block scalar's body was previously dropped entirely by the inline-only
// extraction, which let a gate hide inside one and skip the canonical-surface
// check; this walks the body by relative indentation instead.
function extractRunSteps(jobLines) {
  const steps = [];
  for (let i = 0; i < jobLines.length; i++) {
    const line = jobLines[i];
    const match = /^(\s*)-?\s*run:\s*(.*)$/.exec(line);
    if (!match) {
      continue;
    }
    const stepIndent = match[1].length;
    const rest = match[2].trim();
    if (/^[|>][+-]?$/.test(rest)) {
      const body = [];
      let bodyIndent = null;
      let j = i + 1;
      for (; j < jobLines.length; j++) {
        const bodyLine = jobLines[j];
        if (bodyLine.trim().length === 0) {
          continue;
        }
        const indentMatch = /^(\s*)/.exec(bodyLine);
        const indent = indentMatch[1].length;
        if (bodyIndent === null) {
          if (indent <= stepIndent) {
            break;
          }
          bodyIndent = indent;
        }
        if (indent < bodyIndent) {
          break;
        }
        body.push(bodyLine.slice(bodyIndent).trim());
      }
      steps.push(body);
    } else if (rest.length > 0) {
      steps.push([rest]);
    }
  }
  return steps;
}

// Provisioning is not a quality gate. Browser binaries cannot come from the
// canonical surface, so a narrow explicit pattern is permitted; anything that
// does not match is a silent divergence. An optional browser argument is
// allowed so a job can install only what it actually needs.
const SETUP_ALLOWLIST =
  /^corepack pnpm --filter @legivum\/web exec playwright install --with-deps( [a-z]+)?$/;

// Any of these appearing outside ./scripts/legivum or the setup allowlist is a
// gate reimplemented by hand. A prior version of this list omitted pnpm,
// corepack, npm, node, bash and make, so a step could invoke a real tool
// through any of them and never be caught.
const FORBIDDEN_TOOL_PATTERN =
  /(^|[\s|&;(])(dotnet|vitest|eslint|prettier|tsc|trivy|docker|pnpm|corepack|npm|npx|node|bash|sh|make)\s/;

test("every workflow file only invokes the canonical command surface", async () => {
  for (const file of await listWorkflowFiles()) {
    const workflow = await readFile(file, "utf8");
    for (const job of parseJobs(workflow)) {
      if (ORCHESTRATION_JOBS.has(job.name)) {
        continue;
      }
      for (const step of extractRunSteps(job.lines)) {
        for (const commandLine of step) {
          const allowed =
            commandLine.startsWith("./scripts/legivum ") ||
            SETUP_ALLOWLIST.test(commandLine);
          assert.ok(
            allowed,
            `${path.basename(file)} job "${job.name}" must call ./scripts/legivum rather than reimplementing a gate; found "${commandLine}"`,
          );
        }
      }
    }
  }
});

test("no workflow file reimplements a gate through a forbidden tool", async () => {
  // Belt and braces for the test above: scans every significant line in every
  // workflow, including orchestration jobs and block-scalar bodies, so a gate
  // cannot hide behind a tool the allowlist-based check does not enumerate.
  for (const file of await listWorkflowFiles()) {
    const workflow = await readFile(file, "utf8");
    const offenders = significantLines(workflow)
      .filter((line) => !/^\s*(uses:|name:)/.test(line.trim()))
      .filter((line) => FORBIDDEN_TOOL_PATTERN.test(line))
      .filter((line) => {
        // The allowed command can appear either inline after `run:` or, for a
        // block scalar, as the trimmed body line itself.
        const runValue = /^\s*-?\s*run:\s*(.*)$/.exec(line);
        const candidate = runValue === null ? line.trim() : runValue[1].trim();
        return !SETUP_ALLOWLIST.test(candidate);
      })
      .map((line) => line.trim());
    assert.deepEqual(
      offenders,
      [],
      `${path.basename(file)} must not reimplement a gate; found direct tool invocation: ${offenders.join(" | ")}`,
    );
  }
});

test("no workflow file runs in the privileged pull_request_target context", async () => {
  for (const file of await listWorkflowFiles()) {
    const workflow = await readFile(file, "utf8");
    assert.equal(
      /pull_request_target/.test(significantLines(workflow).join("\n")),
      false,
      `${path.basename(file)}: pull_request_target would expose secrets to untrusted fork content`,
    );
  }
});

test("no workflow file checks out untrusted pull-request head content", async () => {
  // With pull_request_target banned, this is defense in depth: nothing in this
  // repository legitimately needs a fork's head ref or head sha.
  for (const file of await listWorkflowFiles()) {
    const workflow = await readFile(file, "utf8");
    assert.equal(
      /pull_request\.head\.(sha|ref)/.test(significantLines(workflow).join("\n")),
      false,
      `${path.basename(file)}: checking out a fork's head content is not a supported pattern here`,
    );
  }
});

test("every workflow file's token is read-only", async () => {
  for (const file of await listWorkflowFiles()) {
    const workflow = await readFile(file, "utf8");
    assert.match(
      workflow,
      /^permissions:\s*$/m,
      `${path.basename(file)} must declare a top-level permissions block`,
    );
    const sig = significantLines(workflow);
    const writeAll = sig.filter((line) =>
      /^\s{2,}permissions:\s*write-all\s*$/.test(line),
    );
    assert.deepEqual(
      writeAll,
      [],
      `${path.basename(file)}: permissions: write-all grants broad write access and is banned like an explicit write scope`,
    );
    const granted = sig
      .filter((line) => /^\s{2,}[a-z-]+:\s*(read|write|none)\s*$/.test(line))
      .map((line) => line.trim());
    const writes = granted.filter((entry) => /:\s*write$/.test(entry));
    assert.deepEqual(
      writes,
      [],
      `${path.basename(file)}: no job may request write scope by default; found ${writes.join(", ")}`,
    );
  }
});

test("every action reference in every workflow file is pinned to a commit SHA", async () => {
  for (const file of await listWorkflowFiles()) {
    const workflow = await readFile(file, "utf8");
    const uses = significantLines(workflow)
      .map((line) => /^\s*-?\s*uses:\s*(\S+)/.exec(line))
      .filter((match) => match !== null)
      .map((match) => match[1]);

    assert.ok(
      uses.length > 0,
      `${path.basename(file)} must reference at least one action`,
    );
    const floating = uses.filter((reference) => {
      const at = reference.lastIndexOf("@");
      return at === -1 || !/^[0-9a-f]{40}$/.test(reference.slice(at + 1));
    });
    assert.deepEqual(
      floating,
      [],
      `${path.basename(file)}: actions must be pinned to a 40-character commit SHA; found ${floating.join(", ")}`,
    );
  }
});

test("the CI workflow exists and is named ci", async () => {
  const workflow = await readCiWorkflow();
  assert.match(
    workflow,
    /^name:\s*ci\s*$/m,
    "workflow name must be exactly `ci` so the check reports as `ci / required`",
  );
});

test("CI runs on pull request and merge queue events", async () => {
  const workflow = await readCiWorkflow();
  for (const event of REQUIRED_EVENTS) {
    assert.match(
      workflow,
      new RegExp(`^ {2}${event}:`, "m"),
      `D-117 requires CI to run on ${event}`,
    );
  }
});

test("the aggregate required job always reports a result", async () => {
  const workflow = await readCiWorkflow();
  const block = jobBlock(workflow, AGGREGATE_JOB);
  assert.match(
    block,
    /if:\s*\$\{\{\s*always\(\)\s*\}\}/,
    "the required job must use if: ${{ always() }} so a skip or cancel cannot make the check vanish",
  );
});

test("the required job depends on every other job", async () => {
  const workflow = await readCiWorkflow();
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
  const workflow = await readCiWorkflow();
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

test("CI derives the toolchain from the repository pins", async () => {
  const workflow = await readCiWorkflow();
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

test("CI invokes every command the verification manifest requires", async () => {
  // A prior version of this suite never checked the correspondence between
  // .legivum/verification/M0-CI-001.json and the workflow, so deleting a gate's
  // run step left every test green. Each required command must appear as a
  // literal `./scripts/legivum <command>` invocation somewhere in ci.yml.
  const manifest = JSON.parse(
    await readFile(
      path.join(repositoryRoot, ".legivum", "verification", "M0-CI-001.json"),
      "utf8",
    ),
  );
  const workflow = await readCiWorkflow();
  const invoked = new Set(
    significantLines(workflow)
      .map((line) => /run:\s*\.\/scripts\/legivum\s+(\S+)/.exec(line))
      .filter((match) => match !== null)
      .map((match) => match[1]),
  );

  const missing = manifest.requiredCommands.filter(
    (command) => !invoked.has(command),
  );
  assert.deepEqual(
    missing,
    [],
    `every manifest-required command must be invoked by ci.yml; missing ${missing.join(", ")}`,
  );
});
