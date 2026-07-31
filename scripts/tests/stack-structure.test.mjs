import assert from "node:assert/strict";
import test from "node:test";

import { DeploymentContractError } from "../deployment/contract.mjs";
import {
  parseHealthStatus,
  parseHostPortBindings,
  parseMigrationHistoryCount,
  parseServiceContainerId,
} from "../deployment/stack.mjs";

test("parseHealthStatus reads a reported container health state", () => {
  const raw = JSON.stringify([
    { State: { Status: "running", Health: { Status: "healthy" } } },
  ]);
  assert.deepEqual(parseHealthStatus(raw), {
    hasHealthcheck: true,
    status: "healthy",
    running: true,
  });
});

test("parseHealthStatus reports a missing healthcheck", () => {
  const raw = JSON.stringify([{ State: { Status: "running" } }]);
  assert.deepEqual(parseHealthStatus(raw), {
    hasHealthcheck: false,
    status: null,
    running: true,
  });
});

test("parseHealthStatus reports a non-running container", () => {
  const raw = JSON.stringify([
    { State: { Status: "exited", Health: { Status: "unhealthy" } } },
  ]);
  assert.deepEqual(parseHealthStatus(raw), {
    hasHealthcheck: true,
    status: "unhealthy",
    running: false,
  });
});

test("parseHealthStatus rejects malformed inspection output", () => {
  assert.throws(() => parseHealthStatus("not json"), DeploymentContractError);
  assert.throws(() => parseHealthStatus("[]"), DeploymentContractError);
});

test("parseServiceContainerId never treats a failed status read as absence", () => {
  assert.throws(
    () =>
      parseServiceContainerId({
        exitCode: 1,
        stdout: "",
        stderr: "transient compose failure /secret/path",
      }),
    /Docker compose failed with exit code 1\./,
  );

  assert.equal(
    parseServiceContainerId({ exitCode: 0, stdout: "", stderr: "" }),
    "",
  );
  assert.equal(
    parseServiceContainerId({
      exitCode: 0,
      stdout: "first\nreplacement\n",
      stderr: "",
    }),
    "replacement",
  );
});

test("parseHostPortBindings flattens published host bindings", () => {
  const raw = JSON.stringify([
    {
      NetworkSettings: {
        Ports: {
          "8080/tcp": [{ HostIp: "127.0.0.1", HostPort: "49160" }],
        },
      },
    },
  ]);
  assert.deepEqual(parseHostPortBindings(raw), [
    { hostIp: "127.0.0.1", hostPort: "49160" },
  ]);
});

test("parseHostPortBindings returns nothing for an unpublished service", () => {
  const raw = JSON.stringify([
    { NetworkSettings: { Ports: { "5432/tcp": null } } },
  ]);
  assert.deepEqual(parseHostPortBindings(raw), []);
});

test("parseMigrationHistoryCount reads a single integer row", () => {
  assert.equal(parseMigrationHistoryCount("1\n"), 1);
  assert.equal(parseMigrationHistoryCount("  3  "), 3);
});

test("parseMigrationHistoryCount rejects non-numeric output", () => {
  assert.throws(
    () => parseMigrationHistoryCount("ERROR: relation does not exist"),
    DeploymentContractError,
  );
  assert.throws(() => parseMigrationHistoryCount(""), DeploymentContractError);
});
