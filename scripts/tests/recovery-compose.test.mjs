import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";

import {
  RECOVERY_IMAGE,
  evaluateRecoveryComposeStructure,
} from "../deployment/recovery-compose.mjs";

const PASSWORD_SECRET = "recovery_database_password";
const PASSWORD_TARGET = "/run/secrets/recovery_database_password";
const repositoryRoot = path.resolve(
  path.dirname(fileURLToPath(import.meta.url)),
  "../..",
);

function recoveryConfig({ external = false } = {}) {
  const services = {
    backup: {
      image: RECOVERY_IMAGE,
      profiles: ["recovery"],
      entrypoint: ["/opt/legivum/recovery/backup.sh"],
      restart: "no",
      user: "1000:1654",
      read_only: true,
      cap_drop: ["ALL"],
      security_opt: ["no-new-privileges:true"],
      tmpfs: ["/tmp:size=16m,mode=1777"],
      environment: {
        LEGIVUM_BACKUP_ROOT: "/backups",
        LEGIVUM_MEDIA_ROOT: "/media/covers",
        LEGIVUM_IMAGE_REFERENCE: "legivum:0.0.0",
        LEGIVUM_POSTGRES_PASSWORD_FILE: PASSWORD_TARGET,
        PGDATABASE: "legivum",
        PGHOST: external ? "postgres.example.test" : "database",
        PGPORT: "5432",
        PGUSER: "legivum",
      },
      secrets: [{ source: PASSWORD_SECRET, target: PASSWORD_TARGET }],
      volumes: [
        {
          type: "bind",
          source: "/srv/legivum/backups",
          target: "/backups",
          bind: { create_host_path: false },
        },
        {
          type: "bind",
          source: "/srv/legivum/scripts/recovery",
          target: "/opt/legivum/recovery",
          read_only: true,
          bind: { create_host_path: false },
        },
        {
          type: "volume",
          source: "media-data",
          target: "/media",
          read_only: true,
        },
      ],
      ...(external
        ? {}
        : {
            depends_on: {
              database: { condition: "service_healthy", required: true },
            },
          }),
    },
    "restore-database": {
      image: RECOVERY_IMAGE,
      profiles: ["recovery"],
      restart: "no",
      user: "70:70",
      read_only: true,
      cap_drop: ["ALL"],
      security_opt: ["no-new-privileges:true"],
      tmpfs: [
        "/var/lib/postgresql:size=256m,uid=70,gid=70,mode=0700",
        "/var/run/postgresql:size=4m,uid=70,gid=70,mode=0775",
        "/tmp:size=16m,uid=70,gid=70,mode=1777",
      ],
      secrets: [{ source: PASSWORD_SECRET, target: PASSWORD_TARGET }],
      networks: { "recovery-internal": null },
    },
    "restore-check": {
      image: RECOVERY_IMAGE,
      profiles: ["recovery"],
      entrypoint: ["/opt/legivum/recovery/restore-check.sh"],
      command: ["/backups/legivum-backup-example"],
      restart: "no",
      user: "1000:1000",
      read_only: true,
      cap_drop: ["ALL"],
      security_opt: ["no-new-privileges:true"],
      tmpfs: [
        "/tmp:size=16m,mode=1777",
        "/restored-media:size=1100m,uid=1000,gid=1000,mode=0700",
      ],
      environment: {
        LEGIVUM_POSTGRES_PASSWORD_FILE: PASSWORD_TARGET,
        LEGIVUM_RESTORE_MEDIA_ROOT: "/restored-media",
        PGHOST: "restore-database",
        PGPORT: "5432",
        PGDATABASE: "legivum_restore",
        PGUSER: "postgres",
      },
      secrets: [{ source: PASSWORD_SECRET, target: PASSWORD_TARGET }],
      networks: { "recovery-internal": null },
      volumes: [
        {
          type: "bind",
          source: "/srv/legivum/backups",
          target: "/backups",
          read_only: true,
          bind: { create_host_path: false },
        },
        {
          type: "bind",
          source: "/srv/legivum/scripts/recovery",
          target: "/opt/legivum/recovery",
          read_only: true,
          bind: { create_host_path: false },
        },
      ],
      depends_on: {
        "restore-database": {
          condition: "service_healthy",
          required: true,
        },
      },
    },
  };
  if (!external) {
    services.database = { image: "postgres:18.4-alpine" };
  }
  services.app = {
    volumes: [
      {
        type: "volume",
        source: "media-data",
        target: "/var/lib/legivum/media",
      },
    ],
  };
  return {
    services,
    volumes: { "media-data": {} },
    networks: { "recovery-internal": { internal: true } },
    secrets: {
      [PASSWORD_SECRET]: { file: "/srv/legivum/secrets/postgres-password" },
    },
  };
}

function assertionMap(config, external = false) {
  return new Map(
    evaluateRecoveryComposeStructure(config, { external }).map((entry) => [
      entry.name,
      entry.passed,
    ]),
  );
}

test("bundled and external recovery models satisfy every assertion", () => {
  for (const external of [false, true]) {
    const results = evaluateRecoveryComposeStructure(
      recoveryConfig({ external }),
      {
        external,
      },
    );
    assert.ok(results.length >= 14);
    for (const result of results) {
      assert.equal(result.passed, true, `${result.name} (${external})`);
    }
  }
});

test("backup is opt-in, one-shot, non-root, unprivileged, and unpublished", () => {
  const mutations = [
    ["backup-is-opt-in", (service) => (service.profiles = [])],
    ["backup-is-one-shot", (service) => (service.restart = "always")],
    ["backup-runs-as-non-root", (service) => (service.user = "0")],
    [
      "backup-root-filesystem-is-read-only",
      (service) => (service.read_only = false),
    ],
    ["backup-forbids-new-privileges", (service) => (service.security_opt = [])],
    ["backup-drops-all-capabilities", (service) => (service.cap_drop = [])],
    ["backup-has-bounded-tmpfs", (service) => (service.tmpfs = ["/tmp"])],
    ["backup-has-no-ports", (service) => (service.ports = ["5432:5432"])],
  ];
  for (const [assertion, mutate] of mutations) {
    const config = recoveryConfig();
    mutate(config.services.backup);
    assert.equal(assertionMap(config).get(assertion), false, assertion);
  }
});

test("backup identity, entrypoint, mounts, and secret wiring are exact", () => {
  const mutations = [
    [
      "backup-uses-pinned-recovery-image",
      (service) => (service.image = "postgres:latest"),
    ],
    ["backup-entrypoint-is-fixed", (service) => (service.entrypoint = ["sh"])],
    [
      "backup-output-is-a-controlled-bind",
      (service) => (service.volumes[0].bind.create_host_path = true),
    ],
    [
      "backup-scripts-are-read-only",
      (service) => (service.volumes[1].read_only = false),
    ],
    [
      "backup-secret-is-file-backed-and-wired",
      (service, config) => delete config.secrets[PASSWORD_SECRET].file,
    ],
    [
      "backup-environment-is-complete",
      (service) => delete service.environment.PGHOST,
    ],
  ];
  for (const [assertion, mutate] of mutations) {
    const config = recoveryConfig();
    mutate(config.services.backup, config);
    assert.equal(assertionMap(config).get(assertion), false, assertion);
  }
});

test("bundled backup waits for database health and external backup has no bundled dependency", () => {
  const bundled = recoveryConfig();
  bundled.services.backup.depends_on.database.condition = "service_started";
  assert.equal(
    assertionMap(bundled).get("bundled-backup-waits-for-database-health"),
    false,
  );

  const external = recoveryConfig({ external: true });
  external.services.backup.depends_on = {
    database: { condition: "service_healthy" },
  };
  assert.equal(
    assertionMap(external, true).get("external-backup-has-no-database-service"),
    false,
  );
});

function renderCompose({
  external = false,
  profile = false,
  uid = "1000",
} = {}) {
  const args = ["compose"];
  if (external) {
    args.push("--file", "compose.external-db.yaml");
  }
  if (profile) {
    args.push("--profile", "recovery");
  }
  args.push("config", "--format", "json");
  const output = execFileSync("docker", args, {
    cwd: repositoryRoot,
    encoding: "utf8",
    maxBuffer: 4 * 1024 * 1024,
    env: {
      ...process.env,
      ConnectionStrings__Database_FILE: "/tmp/legivum-connection",
      LEGIVUM_BACKUP_DIRECTORY: "/tmp/legivum-backups",
      LEGIVUM_DB_PASSWORD_FILE: "/tmp/legivum-password",
      LEGIVUM_IMAGE: "legivum:0.0.0",
      LEGIVUM_RECOVERY_DB_PASSWORD_FILE: "/tmp/legivum-password",
      LEGIVUM_RECOVERY_GID: uid,
      LEGIVUM_RECOVERY_PGDATABASE: "legivum",
      LEGIVUM_RECOVERY_PGHOST: "postgres.example.test",
      LEGIVUM_RECOVERY_PGUSER: "legivum",
      LEGIVUM_RECOVERY_UID: uid,
    },
  });
  return JSON.parse(output);
}

test("real rendered Compose models keep backup out of normal startup", () => {
  assert.equal(Object.hasOwn(renderCompose().services, "backup"), false);
  assert.equal(
    Object.hasOwn(renderCompose({ external: true }).services, "backup"),
    false,
  );
});

test("real recovery profile renders both hardened topologies", () => {
  for (const external of [false, true]) {
    const config = renderCompose({ external, profile: true });
    const results = evaluateRecoveryComposeStructure(config, { external });
    for (const result of results) {
      assert.equal(result.passed, true, `${result.name} (${external})`);
    }
  }
});

test("real recovery profile rejects a root uid override", () => {
  const config = renderCompose({ profile: true, uid: "0" });
  assert.equal(assertionMap(config).get("backup-runs-as-non-root"), false);
});

test("restore-check cannot target production and restore storage stays ephemeral", () => {
  const published = recoveryConfig();
  published.services["restore-database"].ports = ["5432:5432"];
  assert.equal(
    assertionMap(published).get(
      "restore-database-is-ephemeral-and-unpublished",
    ),
    false,
  );

  const persistent = recoveryConfig();
  persistent.services["restore-database"].volumes = [
    { type: "volume", source: "database-data", target: "/var/lib/postgresql" },
  ];
  assert.equal(
    assertionMap(persistent).get(
      "restore-database-is-ephemeral-and-unpublished",
    ),
    false,
  );

  const redirected = recoveryConfig();
  redirected.services["restore-check"].environment.PGHOST = "database";
  assert.equal(
    assertionMap(redirected).get("restore-check-target-is-fixed"),
    false,
  );

  const writable = recoveryConfig();
  writable.services["restore-check"].read_only = false;
  assert.equal(
    assertionMap(writable).get("restore-check-is-hardened-and-unpublished"),
    false,
  );
});

test("only restore services can join the internal recovery network", () => {
  const publicNetwork = recoveryConfig();
  publicNetwork.networks["recovery-internal"].internal = false;
  assert.equal(
    assertionMap(publicNetwork).get(
      "restore-services-use-an-isolated-internal-network",
    ),
    false,
  );

  const sourceAttached = recoveryConfig();
  sourceAttached.services.database.networks = { "recovery-internal": null };
  assert.equal(
    assertionMap(sourceAttached).get(
      "restore-services-use-an-isolated-internal-network",
    ),
    false,
  );
});
