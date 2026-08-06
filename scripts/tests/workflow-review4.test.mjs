import assert from "node:assert/strict";
import test from "node:test";

import {
  evaluateAggregateJob,
  evaluateWorkflowPolicy,
} from "../deployment/workflow.mjs";

const SHA = "a".repeat(40);

function workflow(overrides = {}) {
  return {
    name: "ci",
    on: { pull_request: null, merge_group: null },
    permissions: { contents: "read" },
    jobs: {
      verify: {
        permissions: { contents: "read" },
        "runs-on": "ubuntu-latest",
        steps: [{ run: "./scripts/legivum lint" }],
      },
    },
    ...overrides,
  };
}

function assertPolicyRejects(mutator, expected) {
  const candidate = workflow();
  mutator(candidate);
  const result = evaluateWorkflowPolicy(candidate, { fileName: "ci.yml" });
  assert.equal(result.ok, false);
  assert.ok(
    result.violations.some((violation) => violation.includes(expected)),
    `expected a violation containing ${JSON.stringify(expected)}; received ${JSON.stringify(result.violations)}`,
  );
}

test("aggregate condition and script are exact, not substring matches", () => {
  const candidate = workflow();
  candidate.jobs.required = {
    name: "required",
    if: "${{ always() && false }}",
    needs: ["verify"],
    permissions: {},
    "runs-on": "ubuntu-latest",
    "timeout-minutes": 5,
    steps: [
      {
        name: "Assert every gate succeeded",
        env: { GATE_RESULTS: "${{ join(needs.*.result, ' ') }}" },
        run: "# needs.*.result success exit 1\nexit 0",
      },
    ],
  };

  const result = evaluateAggregateJob(candidate);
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

test("gate steps cannot be skipped or made advisory", () => {
  assertPolicyRejects((candidate) => {
    candidate.jobs.verify.steps[0].if = false;
  }, "step if");
  assertPolicyRejects((candidate) => {
    candidate.jobs.verify.steps[0]["continue-on-error"] = true;
  }, "continue-on-error");
});

test("job-level reusable workflows and inherited secrets are default-denied", () => {
  assertPolicyRejects((candidate) => {
    candidate.jobs.verify = {
      uses: "attacker/example/.github/workflows/ci.yml@main",
      secrets: "inherit",
    };
  }, "reusable workflow");
});

test("SHA-looking actions are not accepted unless their identity is approved", () => {
  assertPolicyRejects((candidate) => {
    candidate.jobs.verify.steps = [{ uses: `attacker/action@${SHA}` }];
  }, "approved action");
});

test("unknown shell and environment execution surfaces are default-denied", () => {
  assertPolicyRejects((candidate) => {
    candidate.defaults = { run: { shell: "python" } };
  }, "defaults");
  assertPolicyRejects((candidate) => {
    candidate.jobs.verify.env = { BASH_ENV: "/tmp/attacker" };
  }, "env");
  assertPolicyRejects((candidate) => {
    candidate.jobs.verify.steps[0].shell = "python";
  }, "shell");
});

test("job containers and services are default-denied even when references look pinned", () => {
  assertPolicyRejects((candidate) => {
    candidate.jobs.verify.container = "attacker/image:latest";
  }, "container");
  assertPolicyRejects((candidate) => {
    candidate.jobs.verify.services = {
      database: { image: "attacker/db:latest" },
    };
  }, "services");
});

test("pull request path filters cannot suppress the required check", () => {
  for (const key of ["paths", "paths-ignore"]) {
    assertPolicyRejects((candidate) => {
      candidate.on.pull_request = { [key]: ["docs/**"] };
    }, key);
  }
});
