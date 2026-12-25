import { isDeepStrictEqual } from "node:util";

import { DeploymentContractError } from "./contract.mjs";
import {
  RELEASE_WORKFLOW_PATH,
  evaluateReleaseWorkflow,
} from "./release-workflow.mjs";

const CANONICAL_WORKFLOW_FILE = "ci.yml";
const CANONICAL_WORKFLOW_PATH = ".github/workflows/ci.yml";
const AGGREGATE_JOB_NAME = "required";

const CHECKOUT_ACTION =
  "actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1";
const SETUP_DOTNET_ACTION =
  "actions/setup-dotnet@a98b56852c35b8e3190ac28c8c2271da59106c68";
const SETUP_NODE_ACTION =
  "actions/setup-node@820762786026740c76f36085b0efc47a31fe5020";

const APPROVED_ACTIONS = new Map([
  [CHECKOUT_ACTION, { "persist-credentials": false }],
  [SETUP_DOTNET_ACTION, { "global-json-file": "global.json" }],
  [SETUP_NODE_ACTION, { "node-version-file": ".node-version" }],
]);

const CANONICAL_COMMANDS = new Set([
  "bootstrap",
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
  "build-production",
]);

const PLAYWRIGHT_PROVISIONING = new Set([
  "corepack pnpm --filter @legivum/web exec playwright install --with-deps",
  "corepack pnpm --filter @legivum/web exec playwright install --with-deps chromium",
]);

// Playwright splits every journey over these parts; together they are test-e2e.
const E2E_SHARD_COMMANDS = new Set([
  "./scripts/legivum test-e2e 1/2",
  "./scripts/legivum test-e2e 2/2",
]);

const CHECKOUT_STEP = {
  uses: CHECKOUT_ACTION,
  with: { "persist-credentials": false },
};
const SETUP_DOTNET_STEP = {
  uses: SETUP_DOTNET_ACTION,
  with: { "global-json-file": "global.json" },
};
const SETUP_NODE_STEP = {
  uses: SETUP_NODE_ACTION,
  with: { "node-version-file": ".node-version" },
};
const BOOTSTRAP_STEP = { run: "./scripts/legivum bootstrap" };
const ALL_BROWSERS_STEP = {
  run: "corepack pnpm --filter @legivum/web exec playwright install --with-deps",
};

// The only job that may produce an output. It reads the two commits of the
// pull request merge and says whether the server gates are needed.
const SCOPE_JOB_NAME = "scope";
const EXPECTED_SCOPE_JOB = Object.freeze({
  name: SCOPE_JOB_NAME,
  permissions: { contents: "read" },
  "runs-on": "ubuntu-latest",
  "timeout-minutes": 5,
  outputs: { server: "${{ steps.scope.outputs.server }}" },
  steps: [
    {
      uses: CHECKOUT_ACTION,
      with: { "persist-credentials": false, "fetch-depth": 2 },
    },
    SETUP_NODE_STEP,
    { id: "scope", run: "./scripts/legivum ci-scope" },
  ],
});

const SERVER_CONDITION = "${{ needs.scope.outputs.server == 'true' }}";

const EXPECTED_GATE_JOBS = Object.freeze({
  static: {
    timeout: 20,
    steps: [
      CHECKOUT_STEP,
      SETUP_DOTNET_STEP,
      SETUP_NODE_STEP,
      BOOTSTRAP_STEP,
      { run: "./scripts/legivum format-check" },
      { run: "./scripts/legivum lint" },
      { run: "./scripts/legivum typecheck" },
      { run: "./scripts/legivum test-contract" },
      { run: "./scripts/legivum test-architecture" },
      { run: "./scripts/legivum test-migration" },
      { run: "./scripts/legivum build-production" },
    ],
  },
  fast: {
    timeout: 20,
    steps: [
      CHECKOUT_STEP,
      SETUP_DOTNET_STEP,
      SETUP_NODE_STEP,
      BOOTSTRAP_STEP,
      {
        run: "corepack pnpm --filter @legivum/web exec playwright install --with-deps chromium",
      },
      { run: "./scripts/legivum test-fast" },
    ],
  },
  "e2e-1": {
    timeout: 20,
    steps: [
      CHECKOUT_STEP,
      SETUP_NODE_STEP,
      BOOTSTRAP_STEP,
      ALL_BROWSERS_STEP,
      { run: "./scripts/legivum test-e2e 1/2" },
    ],
  },
  "e2e-2": {
    timeout: 20,
    steps: [
      CHECKOUT_STEP,
      SETUP_NODE_STEP,
      BOOTSTRAP_STEP,
      ALL_BROWSERS_STEP,
      { run: "./scripts/legivum test-e2e 2/2" },
    ],
  },
  security: {
    timeout: 30,
    steps: [
      CHECKOUT_STEP,
      SETUP_DOTNET_STEP,
      SETUP_NODE_STEP,
      BOOTSTRAP_STEP,
      { run: "./scripts/legivum test-security" },
    ],
  },
  integration: {
    server: true,
    timeout: 30,
    steps: [
      CHECKOUT_STEP,
      SETUP_DOTNET_STEP,
      SETUP_NODE_STEP,
      BOOTSTRAP_STEP,
      { run: "./scripts/legivum test-integration" },
    ],
  },
  deployment: {
    server: true,
    timeout: 30,
    steps: [
      CHECKOUT_STEP,
      SETUP_DOTNET_STEP,
      SETUP_NODE_STEP,
      BOOTSTRAP_STEP,
      { run: "./scripts/legivum test-deployment" },
    ],
  },
});

const REQUIRED_NEEDS = Object.freeze([
  SCOPE_JOB_NAME,
  ...Object.keys(EXPECTED_GATE_JOBS),
]);

function isServerGate(jobName) {
  return (
    Object.hasOwn(EXPECTED_GATE_JOBS, jobName) &&
    EXPECTED_GATE_JOBS[jobName].server === true
  );
}

function resultsExpression(jobNames) {
  return jobNames.map((name) => `\${{ needs.${name}.result }}`).join(" ");
}

export const AGGREGATE_ENVIRONMENT = Object.freeze({
  SERVER_SCOPE: "${{ needs.scope.outputs.server }}",
  GATE_RESULTS: resultsExpression(
    REQUIRED_NEEDS.filter((name) => !isServerGate(name)),
  ),
  SERVER_RESULTS: resultsExpression(REQUIRED_NEEDS.filter(isServerGate)),
});
// A server gate must succeed when the scope asks for it and must be skipped
// when it does not. An unknown scope, a failure or a cancellation is red.
export const AGGREGATE_SCRIPT = `case "\${SERVER_SCOPE}" in
  true) server_expected='success' ;;
  false) server_expected='skipped' ;;
  *)
    echo "::error::The change scope is unknown."
    exit 1
    ;;
esac
echo "gate results: \${GATE_RESULTS}"
for result in \${GATE_RESULTS}; do
  if [ "\${result}" != 'success' ]; then
    echo "::error::A required gate did not succeed (\${result})."
    exit 1
  fi
done
echo "server gate results: \${SERVER_RESULTS} (expected \${server_expected})"
for result in \${SERVER_RESULTS}; do
  if [ "\${result}" != "\${server_expected}" ]; then
    echo "::error::A server gate did not end as expected (\${result})."
    exit 1
  fi
done
echo "All required gates succeeded."
`;

function requireObject(value, message) {
  if (value === null || typeof value !== "object" || Array.isArray(value)) {
    throw new DeploymentContractError(message);
  }
  return value;
}

function unexpectedKeys(value, allowed) {
  return Object.keys(value).filter((key) => !allowed.has(key));
}

function exactCanonicalCommand(value) {
  if (typeof value !== "string") {
    return null;
  }
  if (E2E_SHARD_COMMANDS.has(value)) {
    return "test-e2e";
  }
  const match = /^\.\/scripts\/legivum ([a-z0-9-]+)$/.exec(value);
  return match && CANONICAL_COMMANDS.has(match[1]) ? match[1] : null;
}

export function isOrchestrationJob(fileName, jobName) {
  return fileName === CANONICAL_WORKFLOW_FILE && jobName === AGGREGATE_JOB_NAME;
}

function evaluateEvents(events, fileName, violations) {
  const expected = { pull_request: null, merge_group: null };
  if (!isDeepStrictEqual(events, expected)) {
    const pullRequest =
      events !== null && typeof events === "object" && !Array.isArray(events)
        ? events.pull_request
        : undefined;
    if (
      pullRequest !== null &&
      typeof pullRequest === "object" &&
      !Array.isArray(pullRequest)
    ) {
      for (const filter of ["paths", "paths-ignore"]) {
        if (Object.hasOwn(pullRequest, filter)) {
          violations.push(
            `${fileName}: pull_request ${filter} can suppress the required check`,
          );
        }
      }
    }
    violations.push(
      `${fileName}: events must be exactly pull_request and merge_group without filters`,
    );
  }
}

function evaluateActionStep(step, context, violations) {
  const unexpected = unexpectedKeys(step, new Set(["name", "uses", "with"]));
  if (unexpected.length > 0) {
    violations.push(
      `${context}: action step has unapproved fields: ${unexpected.join(", ")}`,
    );
  }
  if (!APPROVED_ACTIONS.has(step.uses)) {
    violations.push(`${context}: uses must reference an exact approved action`);
    return;
  }
  if (!isDeepStrictEqual(step.with ?? {}, APPROVED_ACTIONS.get(step.uses))) {
    violations.push(
      `${context}: approved action inputs must match the exact contract`,
    );
  }
}

function evaluateRunStep(step, context, violations) {
  const unexpected = unexpectedKeys(step, new Set(["name", "run"]));
  for (const field of unexpected) {
    if (field === "if") {
      violations.push(`${context}: gate step if conditions are not allowed`);
    } else if (field === "continue-on-error") {
      violations.push(`${context}: gate step continue-on-error is not allowed`);
    } else if (field === "shell") {
      violations.push(`${context}: custom step shell is not allowed`);
    } else if (field === "env") {
      violations.push(`${context}: gate step env is not allowed`);
    } else {
      violations.push(`${context}: run step has an unapproved field: ${field}`);
    }
  }
  if (
    exactCanonicalCommand(step.run) === null &&
    !PLAYWRIGHT_PROVISIONING.has(step.run)
  ) {
    violations.push(
      `${context}: run must be one exact approved command with no additional shell content`,
    );
  }
}

function evaluateGateJob(job, jobName, fileName, violations) {
  const context = `${fileName} job "${jobName}"`;
  const allowed = new Set([
    "name",
    "permissions",
    "runs-on",
    "timeout-minutes",
    "steps",
  ]);
  if (isServerGate(jobName)) {
    allowed.add("needs").add("if");
    if (job.needs !== SCOPE_JOB_NAME || job.if !== SERVER_CONDITION) {
      violations.push(
        `${context}: may be left out only by the exact scope condition`,
      );
    }
  }
  const unexpected = unexpectedKeys(job, allowed);
  for (const field of unexpected) {
    if (field === "uses" || field === "secrets" || field === "with") {
      violations.push(
        `${context}: job-level reusable workflow calls are not approved`,
      );
    } else if (field === "container") {
      violations.push(`${context}: job container is not approved`);
    } else if (field === "services") {
      violations.push(`${context}: job services are not approved`);
    } else if (field === "env") {
      violations.push(`${context}: job env is not allowed`);
    } else if (field === "defaults" || field === "shell") {
      violations.push(`${context}: custom job shell/defaults are not allowed`);
    } else {
      violations.push(`${context}: unapproved job field: ${field}`);
    }
  }

  if (!isDeepStrictEqual(job.permissions, { contents: "read" })) {
    violations.push(`${context}: permissions must be exactly contents: read`);
  }
  if (job["runs-on"] !== "ubuntu-latest") {
    violations.push(`${context}: runs-on must be exactly ubuntu-latest`);
  }
  if (!Array.isArray(job.steps) || job.steps.length === 0) {
    violations.push(`${context}: must define non-empty local steps`);
    return;
  }
  for (const [index, value] of job.steps.entries()) {
    const step = requireObject(
      value,
      `${context} step ${index} must be an object.`,
    );
    const stepContext = `${context} step ${index}`;
    const hasUses = Object.hasOwn(step, "uses");
    const hasRun = Object.hasOwn(step, "run");
    if (hasUses === hasRun) {
      violations.push(`${stepContext}: must define exactly one of uses or run`);
    } else if (hasUses) {
      evaluateActionStep(step, stepContext, violations);
    } else {
      evaluateRunStep(step, stepContext, violations);
    }
  }
}

// Generic GitHub Actions security is delegated to Zizmor. This policy is the
// intentionally narrow, default-deny Legivum execution contract: it accepts
// only the repository's known events, permissions, actions and local command
// surfaces. Adding a new execution mechanism requires an explicit contract
// change instead of hoping a denylist happens to recognize it.
export function evaluateWorkflowPolicy(workflow, { fileName }) {
  requireObject(
    workflow,
    `${fileName}: a workflow document must be an object.`,
  );
  const violations = [];

  const unexpected = unexpectedKeys(
    workflow,
    new Set(["name", "on", "permissions", "concurrency", "env", "jobs"]),
  );
  for (const field of unexpected) {
    violations.push(`${fileName}: unapproved top-level field ${field}`);
  }
  if (unexpected.includes("defaults")) {
    violations.push(`${fileName}: workflow defaults are not allowed`);
  }
  if (workflow.name !== "ci") {
    violations.push(`${fileName}: workflow name must be exactly ci`);
  }
  evaluateEvents(workflow.on, fileName, violations);
  if (!isDeepStrictEqual(workflow.permissions, { contents: "read" })) {
    violations.push(`${fileName}: permissions must be exactly contents: read`);
  }
  if (
    !isDeepStrictEqual(workflow.concurrency, {
      group: "ci-${{ github.workflow }}-${{ github.ref }}",
      "cancel-in-progress": true,
    })
  ) {
    violations.push(
      `${fileName}: concurrency must match the exact CI contract`,
    );
  }
  if (
    !isDeepStrictEqual(workflow.env, {
      DOTNET_CLI_TELEMETRY_OPTOUT: "1",
      DOTNET_NOLOGO: "1",
    })
  ) {
    violations.push(
      `${fileName}: top-level env must match the exact safe allowlist`,
    );
  }

  const jobs = requireObject(
    workflow.jobs,
    `${fileName}: workflow must declare jobs.`,
  );
  for (const [jobName, value] of Object.entries(jobs)) {
    const job = requireObject(
      value,
      `${fileName} job "${jobName}" must be an object.`,
    );
    if (isOrchestrationJob(fileName, jobName)) {
      continue;
    }
    if (fileName === CANONICAL_WORKFLOW_FILE && jobName === SCOPE_JOB_NAME) {
      if (!isDeepStrictEqual(job, EXPECTED_SCOPE_JOB)) {
        violations.push(`${fileName}: the scope job must match its contract`);
      }
      continue;
    }
    evaluateGateJob(job, jobName, fileName, violations);
  }

  return { ok: violations.length === 0, violations };
}

export function evaluateAggregateJob(
  workflow,
  { aggregateJobName = "required" } = {},
) {
  const jobs = requireObject(workflow.jobs, "workflow must declare jobs.");
  const aggregate = jobs[aggregateJobName];
  if (aggregate === undefined) {
    return {
      ok: false,
      violations: [
        `workflow must define the ${aggregateJobName} aggregate job`,
      ],
    };
  }
  requireObject(aggregate, "the required aggregate job must be an object");

  const violations = [];
  const unexpected = unexpectedKeys(
    aggregate,
    new Set([
      "name",
      "if",
      "needs",
      "permissions",
      "runs-on",
      "timeout-minutes",
      "steps",
    ]),
  );
  if (unexpected.length > 0) {
    violations.push(
      `the required job has unapproved fields: ${unexpected.join(", ")}`,
    );
  }
  if (aggregate.name !== "required") {
    violations.push("the required job name must be exactly required");
  }
  if (aggregate.if !== "${{ always() }}") {
    violations.push(
      "the required job must use the exact if: ${{ always() }} condition",
    );
  }
  const expectedNeeds = [...REQUIRED_NEEDS].sort();
  const needs = Array.isArray(aggregate.needs)
    ? [...aggregate.needs].sort()
    : [];
  if (!isDeepStrictEqual(needs, expectedNeeds)) {
    violations.push(
      `the required job needs set must be exactly ${REQUIRED_NEEDS.join(", ")}`,
    );
  }
  if (!isDeepStrictEqual(aggregate.permissions, {})) {
    violations.push("the required job permissions must be exactly empty");
  }
  if (aggregate["runs-on"] !== "ubuntu-latest") {
    violations.push("the required job runs-on must be exactly ubuntu-latest");
  }
  if (aggregate["timeout-minutes"] !== 5) {
    violations.push("the required job timeout-minutes must be exactly 5");
  }
  const expectedStep = {
    name: "Assert every gate succeeded",
    env: AGGREGATE_ENVIRONMENT,
    run: AGGREGATE_SCRIPT,
  };
  if (!isDeepStrictEqual(aggregate.steps, [expectedStep])) {
    violations.push(
      "the required job must contain the exact aggregate step contract",
    );
  }

  return { ok: violations.length === 0, violations };
}

export function evaluateCanonicalWorkflow(workflow) {
  const jobs = requireObject(workflow.jobs, "workflow must declare jobs.");
  const violations = [];
  const expectedJobNames = [...REQUIRED_NEEDS, AGGREGATE_JOB_NAME].sort();
  if (!isDeepStrictEqual(Object.keys(jobs).sort(), expectedJobNames)) {
    violations.push(
      `ci.yml jobs must be exactly ${REQUIRED_NEEDS.join(", ")}, ${AGGREGATE_JOB_NAME}`,
    );
  }
  for (const [jobName, contract] of Object.entries(EXPECTED_GATE_JOBS)) {
    const job = jobs[jobName];
    if (job === null || typeof job !== "object" || Array.isArray(job)) {
      violations.push(`ci.yml must define the ${jobName} gate job`);
      continue;
    }
    if (job.name !== jobName) {
      violations.push(`ci.yml job ${jobName} name must match its identifier`);
    }
    if (job["timeout-minutes"] !== contract.timeout) {
      violations.push(
        `ci.yml job ${jobName} timeout must match the exact contract`,
      );
    }
    if (!isDeepStrictEqual(job.steps, contract.steps)) {
      violations.push(
        `ci.yml job ${jobName} steps must match the exact contract`,
      );
    }
  }
  return { ok: violations.length === 0, violations };
}

export function evaluateManifestCorrespondence(workflow, manifest) {
  const jobs = requireObject(workflow.jobs, "workflow must declare jobs.");
  const invoked = new Set();
  for (const job of Object.values(jobs)) {
    if (job === null || typeof job !== "object" || !Array.isArray(job.steps)) {
      continue;
    }
    for (const step of job.steps) {
      if (
        step !== null &&
        typeof step === "object" &&
        unexpectedKeys(step, new Set(["name", "run"])).length === 0
      ) {
        const command = exactCanonicalCommand(step.run);
        if (command !== null) {
          invoked.add(command);
        }
      }
    }
  }
  const missing = manifest.requiredCommands.filter(
    (command) => !invoked.has(command),
  );
  const required = new Set(manifest.requiredCommands);
  const unexpected = [...invoked].filter((command) => !required.has(command));
  return {
    ok: missing.length === 0 && unexpected.length === 0,
    violations: [
      ...missing.map(
        (command) =>
          `every manifest-required command must be an effective gate; missing ${command}`,
      ),
      ...unexpected.map(
        (command) =>
          `every effective gate must be manifest-required; missing ${command}`,
      ),
    ],
  };
}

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

// This is the one policy pipeline used by test-security and by the real-yq
// regression tests. Requiring the exact workflow collection prevents an
// unreviewed workflow from acquiring a new execution surface.
export function evaluateWorkflowCollection(
  workflows,
  { manifest, restatedVersions },
) {
  if (!(workflows instanceof Map)) {
    throw new DeploymentContractError(
      "Parsed workflows must be supplied as a map.",
    );
  }
  const violations = [];
  if (
    !isDeepStrictEqual([...workflows.keys()].sort(), [
      CANONICAL_WORKFLOW_PATH,
      RELEASE_WORKFLOW_PATH,
    ])
  ) {
    violations.push(
      "the approved workflow set must contain only ci.yml and release.yml",
    );
  }
  const releaseWorkflow = workflows.get(RELEASE_WORKFLOW_PATH);
  if (releaseWorkflow !== undefined) {
    violations.push(...evaluateReleaseWorkflow(releaseWorkflow).violations);
  }
  const ciWorkflow = workflows.get(CANONICAL_WORKFLOW_PATH);
  if (ciWorkflow !== undefined) {
    violations.push(
      ...evaluateWorkflowPolicy(ciWorkflow, {
        fileName: CANONICAL_WORKFLOW_FILE,
      }).violations,
      ...evaluateCanonicalWorkflow(ciWorkflow).violations,
      ...evaluateAggregateJob(ciWorkflow).violations,
      ...evaluateManifestCorrespondence(ciWorkflow, manifest).violations,
      ...evaluateToolchainDerivation(ciWorkflow, { restatedVersions })
        .violations,
    );
  }
  return { ok: violations.length === 0, violations };
}
