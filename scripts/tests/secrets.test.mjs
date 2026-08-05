import assert from "node:assert/strict";
import test from "node:test";

import { DeploymentContractError } from "../deployment/contract.mjs";
import { createSecretRegistry } from "../deployment/secrets.mjs";

test("minted canaries are random, unique, and registered", () => {
  const registry = createSecretRegistry();
  const password = registry.mint("database-password");
  const clientPassword = registry.mint("failed-migrator-client-password");
  assert.notEqual(password, clientPassword);
  assert.match(password, /^legivum-canary-[0-9a-f]{48}$/);
  assert.match(clientPassword, /^legivum-canary-[0-9a-f]{48}$/);
  assert.equal(registry.size, 2);
  assert.deepEqual(new Set(registry.values()), new Set([password, clientPassword]));
});

test("mint rejects a blank or duplicate label", () => {
  const registry = createSecretRegistry();
  registry.mint("database-password");
  assert.throws(
    () => registry.mint("database-password"),
    DeploymentContractError,
  );
  assert.throws(() => registry.mint(""), DeploymentContractError);
});

test("a canary introduced only after restart is detected at scenario end", () => {
  const registry = createSecretRegistry();
  const password = registry.mint("database-password");
  // The pre-restart phase disclosed nothing, but the accumulated end-of-scenario
  // disclosure carries the credential as if it surfaced only after the restart.
  const disclosure = `pre-restart: clean\npost-restart log Password=${password}`;
  assert.throws(
    () => registry.assertNotDisclosed(disclosure, "fresh-install"),
    (error) => {
      assert.ok(error instanceof DeploymentContractError);
      // The thrown message must never echo the canary value.
      assert.ok(!error.message.includes(password));
      return true;
    },
  );
});

test("a canary present only in unmigrated logs/inspect is detected", () => {
  const registry = createSecretRegistry();
  const password = registry.mint("database-password");
  const disclosure = `inspect {"Env":["ConnectionStrings__Database=...Password=${password}"]}`;
  assert.throws(
    () => registry.assertNotDisclosed(disclosure, "unmigrated"),
    DeploymentContractError,
  );
});

test("the random failed-migrator client credential is detected when leaked", () => {
  const registry = createSecretRegistry();
  registry.mint("database-password");
  const clientPassword = registry.mint("failed-migrator-client-password");
  const disclosure = `migrate log: authentication failed for ${clientPassword}`;
  assert.throws(
    () => registry.assertNotDisclosed(disclosure, "failed-migrator"),
    DeploymentContractError,
  );
});

test("assertNotDisclosed passes for a clean disclosure and scans every canary", () => {
  const registry = createSecretRegistry();
  registry.mint("database-password");
  registry.mint("failed-migrator-client-password");
  assert.deepEqual(
    registry.assertNotDisclosed("nothing secret here", "fresh-install"),
    { scanned: 2 },
  );
});

test("assertNotDisclosed refuses to pass when no canary was registered", () => {
  const registry = createSecretRegistry();
  assert.throws(
    () => registry.assertNotDisclosed("clean", "fresh-install"),
    DeploymentContractError,
  );
});

test("assertNotDisclosed rejects a non-string disclosure and never leaks a path context", () => {
  const registry = createSecretRegistry();
  const value = registry.mint("database-password");
  assert.throws(
    () => registry.assertNotDisclosed(null, "fresh-install"),
    DeploymentContractError,
  );
  assert.throws(
    () => registry.assertNotDisclosed(`leak ${value}`, "/abs/secret/path"),
    (error) => {
      assert.ok(!error.message.includes("/abs/secret/path"));
      assert.ok(!error.message.includes(value));
      return true;
    },
  );
});
