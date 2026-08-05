import assert from "node:assert/strict";
import test from "node:test";

import { DeploymentContractError } from "../deployment/contract.mjs";
import {
  assertNoExternalDatabaseLeftovers,
  createExternalDatabaseContainerArguments,
  createExternalDatabaseVolumeArguments,
  migrationPrecedesApplication,
  parseExternalDatabaseVolumeOwnership,
  parseHealthStatus,
  parseHostPortBindings,
  parseMigrationHistoryCount,
  parseServiceContainerId,
} from "../deployment/stack.mjs";

test("external PostgreSQL cleanup rejects owned container or volume leftovers", () => {
  assert.equal(
    assertNoExternalDatabaseLeftovers({ containers: 0, volumes: 0 }),
    true,
  );
  assert.throws(
    () => assertNoExternalDatabaseLeftovers({ containers: 1, volumes: 0 }),
    /External database cleanup left owned resources behind\./,
  );
  assert.throws(
    () => assertNoExternalDatabaseLeftovers({ containers: 0, volumes: 1 }),
    /External database cleanup left owned resources behind\./,
  );
});

test("external PostgreSQL provisioning uses a file secret and no host port", () => {
  const args = createExternalDatabaseContainerArguments({
    containerName: "legivum-smoke-external-database",
    dataVolumeName: "legivum-smoke-external-database-data",
    networkName: "legivum-smoke_default",
    ownerToken: "owner-123",
    passwordFilePath: "/tmp/legivum/database-password",
    runLabel: "legivum-smoke-run",
  });
  const joined = args.join(" ");

  assert.deepEqual(args.slice(0, 3), ["run", "--detach", "--name"]);
  assert.match(
    joined,
    /POSTGRES_PASSWORD_FILE=\/run\/secrets\/postgres_password/,
  );
  assert.match(
    joined,
    /source=\/tmp\/legivum\/database-password,target=\/run\/secrets\/postgres_password,readonly/,
  );
  assert.match(joined, /--network legivum-smoke_default/);
  assert.match(joined, /--network-alias external-database/);
  assert.match(
    joined,
    /source=legivum-smoke-external-database-data,target=\/var\/lib\/postgresql,volume-nocopy/,
  );
  assert.doesNotMatch(joined, /(?:--publish|-p)(?:\s|=)/);
  assert.equal(args.at(-1), "postgres:18.4-alpine");
});

test("external PostgreSQL provisioning rejects unsafe resource inputs", () => {
  const valid = {
    containerName: "legivum-smoke-external-database",
    dataVolumeName: "legivum-smoke-external-database-data",
    networkName: "legivum-smoke_default",
    ownerToken: "owner-123",
    passwordFilePath: "/tmp/legivum/database-password",
    runLabel: "legivum-smoke-run",
  };
  for (const overrides of [
    { containerName: "../database" },
    { dataVolumeName: "../database-data" },
    { networkName: "network with spaces" },
    { passwordFilePath: "relative/password" },
    { runLabel: "run\nlabel" },
  ]) {
    assert.throws(
      () =>
        createExternalDatabaseContainerArguments({ ...valid, ...overrides }),
      DeploymentContractError,
    );
  }
});

test("external PostgreSQL data volume carries exact run ownership labels", () => {
  const args = createExternalDatabaseVolumeArguments({
    volumeName: "legivum-smoke-external-database-data",
    runLabel: "legivum-smoke-run",
    ownerToken: "owner-123",
  });
  assert.deepEqual(args, [
    "volume",
    "create",
    "--label",
    "com.legivum.smoke.external-database=legivum-smoke-run",
    "--label",
    "com.legivum.smoke.owner=owner-123",
    "legivum-smoke-external-database-data",
  ]);

  const owned = JSON.stringify([
    {
      Name: "legivum-smoke-external-database-data",
      Labels: {
        "com.legivum.smoke.external-database": "legivum-smoke-run",
        "com.legivum.smoke.owner": "owner-123",
      },
    },
  ]);
  assert.equal(
    parseExternalDatabaseVolumeOwnership(owned, {
      volumeName: "legivum-smoke-external-database-data",
      runLabel: "legivum-smoke-run",
      ownerToken: "owner-123",
    }),
    true,
  );

  const foreign = owned.replace("owner-123", "foreign-owner");
  assert.equal(
    parseExternalDatabaseVolumeOwnership(foreign, {
      volumeName: "legivum-smoke-external-database-data",
      runLabel: "legivum-smoke-run",
      ownerToken: "owner-123",
    }),
    false,
  );
});

test("migration completion must precede external application startup", () => {
  const migration = JSON.stringify([
    {
      State: {
        Status: "exited",
        ExitCode: 0,
        FinishedAt: "2026-08-01T09:00:01.000000000Z",
      },
    },
  ]);
  const application = JSON.stringify([
    {
      State: {
        Status: "running",
        StartedAt: "2026-08-01T09:00:01.100000000Z",
      },
    },
  ]);

  assert.equal(migrationPrecedesApplication(migration, application), true);

  const earlyApplication = JSON.stringify([
    {
      State: {
        Status: "running",
        StartedAt: "2026-08-01T09:00:00.900000000Z",
      },
    },
  ]);
  assert.equal(
    migrationPrecedesApplication(migration, earlyApplication),
    false,
  );

  const failedMigration = JSON.stringify([
    {
      State: {
        Status: "exited",
        ExitCode: 1,
        FinishedAt: "2026-08-01T09:00:01.000000000Z",
      },
    },
  ]);
  assert.equal(
    migrationPrecedesApplication(failedMigration, application),
    false,
  );

  const nanosecondMigration = JSON.stringify([
    {
      State: {
        Status: "exited",
        ExitCode: 0,
        FinishedAt: "2026-08-01T09:00:01.000000900Z",
      },
    },
  ]);
  const nanosecondEarlyApplication = JSON.stringify([
    {
      State: {
        Status: "running",
        StartedAt: "2026-08-01T09:00:01.000000100Z",
      },
    },
  ]);
  assert.equal(
    migrationPrecedesApplication(
      nanosecondMigration,
      nanosecondEarlyApplication,
    ),
    false,
  );
});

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
