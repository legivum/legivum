import { DeploymentContractError } from "./contract.mjs";

// Pure GitHub Actions workflow policy, operating on an already-parsed document
// (the JSON `yq` produces from real YAML) rather than on raw text. A prior,
// line-oriented version of these checks was bypassed three times in review by
// syntax this class of parser cannot see past: a quoted job key, a
// flow-mapping `permissions: {contents: write}`, and a forbidden tool with no
// trailing whitespace before end-of-line. None of those constructs exist once
// real YAML has been parsed — a quoted key and an unquoted key become the same
// object property, a flow mapping and a block mapping become the same nested
// object — so operating on the parsed structure closes the whole class rather
// than the three reported instances of it.

// The aggregate job only evaluates ${{ needs.*.result }} in shell; it runs no
// gate of its own and is exempt from the canonical-surface requirement.
export const ORCHESTRATION_JOBS = Object.freeze(["required"]);

// Provisioning is not a quality gate. Browser binaries cannot come from the
// canonical surface, so a narrow explicit pattern is permitted; anything that
// does not match is a silent divergence. An optional browser argument is
// allowed so a job can install only what it actually needs.
const SETUP_ALLOWLIST =
  /^corepack pnpm --filter @legivum\/web exec playwright install --with-deps( [a-z]+)?$/;

// Any of these appearing outside ./scripts/legivum or the setup allowlist is a
// gate reimplemented by hand.
const FORBIDDEN_TOOLS = Object.freeze([
  "dotnet",
  "vitest",
  "eslint",
  "prettier",
  "tsc",
  "trivy",
  "docker",
  "pnpm",
  "corepack",
  "npm",
  "npx",
  "node",
  "bash",
  "sh",
  "make",
]);

function requireObject(value, message) {
  if (value === null || typeof value !== "object" || Array.isArray(value)) {
    throw new DeploymentContractError(message);
  }
  return value;
}

// Splits on shell metacharacters rather than anchoring on `\s`, so a forbidden
// tool immediately followed by a pipe, redirect or end-of-string is still
// found as its own token instead of being fused with the surrounding text.
function tokenizeShellLine(line) {
  return String(line)
    .split(/[\s|&;()<>]+/)
    .map((token) => token.trim())
    .filter((token) => token.length > 0);
}

function runStepLines(step) {
  if (typeof step?.run !== "string") {
    return [];
  }
  return step.run
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter((line) => line.length > 0);
}

// A GitHub Actions `permissions` value is either the string "read-all" /
// "write-all", or a mapping of scope to "read" | "write" | "none". Because
// this runs against the parsed structure, a flow mapping and a block mapping
// arrive as the identical JS object; there is no separate case to bypass.
function evaluatePermissions(permissions) {
  if (permissions === undefined) {
    return { ok: true, reason: null };
  }
  if (typeof permissions === "string") {
    if (permissions === "write-all") {
      return {
        ok: false,
        reason: "permissions: write-all grants broad write access",
      };
    }
    return { ok: true, reason: null };
  }
  const scopes = requireObject(
    permissions,
    "A permissions block must be a mapping or a known shorthand.",
  );
  const writes = Object.entries(scopes).filter(([, value]) => value === "write");
  if (writes.length > 0) {
    return {
      ok: false,
      reason: `write scope requested: ${writes.map(([key]) => key).join(", ")}`,
    };
  }
  return { ok: true, reason: null };
}

function normalizeEvents(onValue, fileName) {
  if (onValue === null || onValue === undefined) {
    return [];
  }
  if (typeof onValue === "string") {
    return [onValue];
  }
  if (Array.isArray(onValue)) {
    return onValue;
  }
  return Object.keys(
    requireObject(onValue, `${fileName}: 'on' must be a string, array, or mapping.`),
  );
}

// Checks one parsed workflow document against every security-relevant rule:
// no pull_request_target, no untrusted fork-head checkout, read-only
// permissions at both the workflow and job level, every action pinned to a
// commit SHA, and every non-orchestration job step confined to the canonical
// command surface. Returns every violation found rather than stopping at the
// first, so a real failure is fully diagnosable from one run.
export function evaluateWorkflowPolicy(workflow, { fileName }) {
  requireObject(workflow, `${fileName}: a workflow document must be an object.`);
  const violations = [];

  const events = normalizeEvents(workflow.on, fileName);
  if (events.includes("pull_request_target")) {
    violations.push(
      `${fileName}: pull_request_target would expose secrets to untrusted fork content`,
    );
  }

  if (workflow.permissions === undefined) {
    violations.push(`${fileName}: workflow must declare a top-level permissions block`);
  } else {
    const top = evaluatePermissions(workflow.permissions);
    if (!top.ok) {
      violations.push(`${fileName}: ${top.reason}`);
    }
  }

  const jobs = requireObject(workflow.jobs, `${fileName}: workflow must declare jobs.`);
  for (const [jobName, job] of Object.entries(jobs)) {
    requireObject(job, `${fileName} job "${jobName}" must be an object.`);

    const jobPermissions = evaluatePermissions(job.permissions);
    if (!jobPermissions.ok) {
      violations.push(`${fileName} job "${jobName}": ${jobPermissions.reason}`);
    }

    const isOrchestration = ORCHESTRATION_JOBS.includes(jobName);
    const steps = Array.isArray(job.steps) ? job.steps : [];
    for (const [index, step] of steps.entries()) {
      requireObject(step, `${fileName} job "${jobName}" step ${index} must be an object.`);

      if (typeof step.uses === "string") {
        const at = step.uses.lastIndexOf("@");
        const ref = at === -1 ? "" : step.uses.slice(at + 1);
        if (!/^[0-9a-f]{40}$/.test(ref)) {
          violations.push(
            `${fileName} job "${jobName}": action "${step.uses}" is not pinned to a commit SHA`,
          );
        }
      }

      const withRef = typeof step.with?.ref === "string" ? step.with.ref : "";
      if (/pull_request\.head\.(sha|ref)/.test(withRef)) {
        violations.push(
          `${fileName} job "${jobName}": checks out untrusted pull-request head content`,
        );
      }

      for (const line of runStepLines(step)) {
        if (SETUP_ALLOWLIST.test(line)) {
          continue;
        }
        if (!isOrchestration && !line.startsWith("./scripts/legivum ")) {
          violations.push(
            `${fileName} job "${jobName}": must call ./scripts/legivum rather than reimplementing a gate; found "${line}"`,
          );
        }
        const forbidden = tokenizeShellLine(line).find((token) =>
          FORBIDDEN_TOOLS.includes(token),
        );
        if (forbidden !== undefined) {
          violations.push(
            `${fileName} job "${jobName}": forbidden tool "${forbidden}" invoked directly; found "${line}"`,
          );
        }
      }
    }
  }

  return { ok: violations.length === 0, violations };
}

// Checks the ci.yml-specific aggregate contract: the named job exists, always
// reports via if: ${{ always() }}, depends on every other job, and its script
// actually evaluates the aggregated results and exits non-zero on anything
// other than success.
export function evaluateAggregateJob(workflow, { aggregateJobName = "required" } = {}) {
  const jobs = requireObject(workflow.jobs, "workflow must declare jobs.");
  const aggregate = jobs[aggregateJobName];
  if (aggregate === undefined) {
    return {
      ok: false,
      violations: [`workflow must define the ${aggregateJobName} aggregate job`],
    };
  }

  const violations = [];
  if (!/always\(\)/.test(String(aggregate.if ?? ""))) {
    violations.push(
      "the required job must use if: ${{ always() }} so a skip or cancel cannot make the check vanish",
    );
  }

  const gates = Object.keys(jobs).filter((name) => name !== aggregateJobName);
  if (gates.length === 0) {
    violations.push("workflow must define at least one gate job");
  }
  const needs = Array.isArray(aggregate.needs)
    ? aggregate.needs
    : typeof aggregate.needs === "string"
      ? [aggregate.needs]
      : [];
  const missing = gates.filter((name) => !needs.includes(name));
  if (missing.length > 0) {
    violations.push(
      `the required job must depend on every gate job; missing ${missing.join(", ")}`,
    );
  }

  // The aggregated result is typically read into an env var (so its value
  // never touches the shell as an interpolated expression) and only then
  // checked in run:, so both must be searched together.
  const steps = Array.isArray(aggregate.steps) ? aggregate.steps : [];
  const script = steps
    .map((step) => {
      const env = requireObject(step.env ?? {}, "A step's env block must be a mapping.");
      return [step.run, ...Object.values(env)].map(String).join("\n");
    })
    .join("\n");
  if (!/needs\.\*\.result/.test(script)) {
    violations.push("the required job must evaluate the aggregated needs results");
  }
  if (!/success/.test(script)) {
    violations.push("the required job must assert that every dependency succeeded");
  }
  if (!/exit 1/.test(script)) {
    violations.push(
      "the required job must exit non-zero when the aggregate result is not success",
    );
  }

  return { ok: violations.length === 0, violations };
}

// Confirms every command a verification manifest requires is actually invoked
// somewhere in the workflow, so a required gate silently dropped from ci.yml
// fails this check instead of leaving CI green.
export function evaluateManifestCorrespondence(workflow, manifest) {
  const jobs = requireObject(workflow.jobs, "workflow must declare jobs.");
  const invoked = new Set();
  for (const job of Object.values(jobs)) {
    for (const step of Array.isArray(job.steps) ? job.steps : []) {
      if (typeof step.run !== "string") {
        continue;
      }
      for (const line of step.run.split(/\r?\n/)) {
        const match = /^\s*\.\/scripts\/legivum\s+(\S+)/.exec(line);
        if (match) {
          invoked.add(match[1]);
        }
      }
    }
  }

  const missing = manifest.requiredCommands.filter((command) => !invoked.has(command));
  return {
    ok: missing.length === 0,
    violations: missing.map(
      (command) => `every manifest-required command must be invoked by the workflow; missing ${command}`,
    ),
  };
}

// Confirms the workflow resolves the toolchain from the repository's own pins
// instead of restating a version, which is how CI silently drifts from the
// contract contributors actually validate against locally.
export function evaluateToolchainDerivation(workflow, { restatedVersions }) {
  const raw = JSON.stringify(workflow);
  const violations = [];
  for (const pinned of restatedVersions) {
    if (raw.includes(pinned)) {
      violations.push(
        `workflow must not restate the pinned version ${pinned}; derive it from the repository instead`,
      );
    }
  }
  if (!raw.includes("global.json")) {
    violations.push("the .NET SDK must be resolved from global.json");
  }
  if (!raw.includes(".node-version")) {
    violations.push("Node must be resolved from .node-version");
  }
  return { ok: violations.length === 0, violations };
}
