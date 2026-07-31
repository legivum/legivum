import assert from "node:assert/strict";
import test from "node:test";

import {
  DeploymentContractError,
  assertCleanTeardown,
  combineFailures,
  countLeftoverLines,
  requireProcessSuccess,
  safeFailureMessage,
  summarizeProcessResult,
} from "../deployment/contract.mjs";

// ---------------------------------------------------------------------------
// Item 3: sanitized Docker/Compose subprocess failures.
// ---------------------------------------------------------------------------

test("summarizeProcessResult never embeds stderr, stdout, secrets, or paths", () => {
  const canary = "legivum-canary-deadbeef";
  const message = summarizeProcessResult("compose", {
    exitCode: 137,
    stderr: `fatal: ${canary} at /home/op/secrets/database-connection`,
    stdout: canary,
  });
  assert.ok(!message.includes(canary));
  assert.ok(!message.includes("/home/op/secrets/database-connection"));
  assert.equal(message, "Docker compose failed with exit code 137.");
});

test("summarizeProcessResult keeps only a safe operation token", () => {
  assert.equal(
    summarizeProcessResult("inspect", { exitCode: 1 }),
    "Docker inspect failed with exit code 1.",
  );
  // A hostile operation token is not echoed verbatim.
  const message = summarizeProcessResult("rm -rf /secret; echo", {
    exitCode: 2,
  });
  assert.ok(!message.includes("/secret"));
  assert.equal(message, "Docker command failed with exit code 2.");
});

// ---------------------------------------------------------------------------
// Item 2: cleanup integrity.
// ---------------------------------------------------------------------------

test("requireProcessSuccess fails closed on a failed listing without leaking", () => {
  const canary = "legivum-canary-deadbeef";
  // A failed `docker ps/network/volume ls` must never be treated as an empty
  // (clean) result — that would infer zero leftovers from a failed command.
  assert.throws(
    () =>
      requireProcessSuccess(
        { exitCode: 1, stdout: "", stderr: `${canary} at /abs/secret` },
        "ps",
      ),
    (error) => {
      assert.ok(error instanceof DeploymentContractError);
      assert.ok(!error.message.includes(canary));
      assert.ok(!error.message.includes("/abs/secret"));
      assert.equal(error.message, "Docker ps failed with exit code 1.");
      return true;
    },
  );
});

test("requireProcessSuccess fails closed on a failed compose logs/ps for disclosure", () => {
  // Disclosure acquisition must fail closed: a nonzero compose logs or compose
  // ps is an error, never silently-omitted data.
  assert.throws(
    () => requireProcessSuccess({ exitCode: 1, stdout: "partial" }, "compose"),
    /Docker compose failed with exit code 1\./,
  );
  assert.throws(
    () => requireProcessSuccess(null, "compose"),
    DeploymentContractError,
  );
});

test("requireProcessSuccess returns the successful result unchanged", () => {
  const result = { exitCode: 0, stdout: "a\nb", stderr: "" };
  assert.equal(requireProcessSuccess(result, "volume"), result);
});

test("countLeftoverLines counts non-empty id lines", () => {
  assert.equal(countLeftoverLines(""), 0);
  assert.equal(countLeftoverLines("\n  \n"), 0);
  assert.equal(countLeftoverLines("abc\n"), 1);
  assert.equal(countLeftoverLines("a\nb\nc\n"), 3);
  assert.equal(countLeftoverLines(null), 0);
});

test("assertCleanTeardown passes only when down succeeded and nothing is left", () => {
  assert.equal(
    assertCleanTeardown(0, { containers: 0, networks: 0, volumes: 0 }),
    true,
  );
});

test("assertCleanTeardown fails on a non-zero down exit without leaking", () => {
  assert.throws(
    () => assertCleanTeardown(1, { containers: 0, networks: 0, volumes: 0 }),
    (error) => {
      assert.ok(error instanceof DeploymentContractError);
      assert.match(error.message, /down exit 1/);
      return true;
    },
  );
});

test("assertCleanTeardown fails for each leftover resource type", () => {
  assert.throws(
    () => assertCleanTeardown(0, { containers: 2, networks: 0, volumes: 0 }),
    /containers=2/,
  );
  assert.throws(
    () => assertCleanTeardown(0, { containers: 0, networks: 1, volumes: 0 }),
    /networks=1/,
  );
  assert.throws(
    () => assertCleanTeardown(0, { containers: 0, networks: 0, volumes: 3 }),
    /volumes=3/,
  );
});

test("combineFailures reports both failures with only sanitized messages", () => {
  const canary = "legivum-canary-cafef00d";
  const primary = new DeploymentContractError(
    "Deployment assertion failed: app-reports-healthy",
  );
  const cleanup = new DeploymentContractError(
    "Compose project cleanup did not fully succeed (volumes=1).",
  );
  const combined = combineFailures(primary, cleanup);
  assert.ok(combined instanceof DeploymentContractError);
  assert.match(combined.message, /app-reports-healthy/);
  assert.match(combined.message, /volumes=1/);

  // A raw primary error carrying a secret/path must not leak into the combined
  // message; only the sanitized cleanup message survives from it.
  const raw = new Error(`boom ${canary} /home/op/secret`);
  const safeCombined = combineFailures(raw, cleanup);
  assert.ok(!safeCombined.message.includes(canary));
  assert.ok(!safeCombined.message.includes("/home/op/secret"));
  assert.match(safeCombined.message, /volumes=1/);
});

test("safeFailureMessage only trusts DeploymentContractError messages", () => {
  assert.equal(
    safeFailureMessage(new DeploymentContractError("stable message")),
    "stable message",
  );
  const leaky = safeFailureMessage(new Error("/abs/path leak"));
  assert.ok(!leaky.includes("/abs/path"));
});
