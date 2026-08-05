import assert from "node:assert/strict";
import test from "node:test";

import { DeploymentContractError } from "../deployment/contract.mjs";
import {
  assertNoSecretCanary,
  evaluateComposeStructure,
  evaluateExternalDatabaseComposeStructure,
} from "../deployment/compose.mjs";

const SECRET_NAME = "database_connection";
const SECRET_TARGET = "/run/secrets/database_connection";

function hardenedConfig(overrides = {}) {
  const base = {
    name: "legivum",
    secrets: {
      [SECRET_NAME]: { name: `legivum_${SECRET_NAME}`, file: "/tmp/secret" },
    },
    volumes: {
      "database-data": { name: "legivum_database-data" },
    },
    services: {
      database: {
        image: "postgres:18.4-alpine",
        healthcheck: { test: ["CMD-SHELL", "pg_isready"], interval: "5s" },
        volumes: [
          {
            type: "volume",
            source: "database-data",
            target: "/var/lib/postgresql",
          },
        ],
      },
      migrate: {
        image: "legivum:0.0.0",
        command: ["migrator/Legivum.Migrator.dll"],
        restart: "no",
        user: "1654",
        read_only: true,
        cap_drop: ["ALL"],
        security_opt: ["no-new-privileges:true"],
        tmpfs: ["/tmp:size=16m"],
        depends_on: {
          database: { condition: "service_healthy", required: true },
        },
        environment: {
          ConnectionStrings__Database_FILE: SECRET_TARGET,
        },
        secrets: [{ source: SECRET_NAME, target: SECRET_TARGET }],
      },
      app: {
        image: "legivum:0.0.0",
        user: "1654",
        read_only: true,
        cap_drop: ["ALL"],
        security_opt: ["no-new-privileges:true"],
        tmpfs: ["/tmp:size=16m"],
        healthcheck: {
          test: ["CMD", "dotnet", "Legivum.Host.dll", "--health-check"],
          interval: "5s",
          timeout: "10s",
          retries: 12,
          start_period: "40s",
        },
        ports: [
          {
            mode: "ingress",
            host_ip: "127.0.0.1",
            target: 8080,
            published: "8080",
            protocol: "tcp",
          },
        ],
        depends_on: {
          database: { condition: "service_healthy", required: true },
          migrate: {
            condition: "service_completed_successfully",
            required: true,
          },
        },
        environment: {
          ConnectionStrings__Database_FILE: SECRET_TARGET,
        },
        secrets: [{ source: SECRET_NAME, target: SECRET_TARGET }],
      },
    },
  };
  return structuredClone({ ...base, ...overrides });
}

function assertionMap(config) {
  return new Map(
    evaluateComposeStructure(config).map((entry) => [entry.name, entry.passed]),
  );
}

function externalDatabaseConfig() {
  const config = hardenedConfig();
  delete config.services.database;
  delete config.services.migrate.depends_on.database;
  delete config.services.app.depends_on.database;
  delete config.volumes["database-data"];
  return config;
}

function externalAssertionMap(config) {
  return new Map(
    evaluateExternalDatabaseComposeStructure(config).map((entry) => [
      entry.name,
      entry.passed,
    ]),
  );
}

test("a hardened compose model passes every structural assertion", () => {
  const results = evaluateComposeStructure(hardenedConfig());
  assert.ok(results.length >= 16);
  for (const result of results) {
    assert.equal(result.passed, true, `expected ${result.name} to pass`);
  }
});

test("a hardened external-database model passes every structural assertion", () => {
  const results = evaluateExternalDatabaseComposeStructure(
    externalDatabaseConfig(),
  );
  assert.ok(results.length >= 15);
  for (const result of results) {
    assert.equal(result.passed, true, `expected ${result.name} to pass`);
  }
});

test("the external-database model excludes the bundled database and its dependencies", () => {
  const bundledService = externalDatabaseConfig();
  bundledService.services.database = hardenedConfig().services.database;
  assert.equal(
    externalAssertionMap(bundledService).get(
      "external-database-service-is-absent",
    ),
    false,
  );

  const migrateDependency = externalDatabaseConfig();
  migrateDependency.services.migrate.depends_on = {
    database: { condition: "service_healthy", required: true },
  };
  assert.equal(
    externalAssertionMap(migrateDependency).get(
      "migrate-has-no-bundled-database-dependency",
    ),
    false,
  );

  const appDependency = externalDatabaseConfig();
  appDependency.services.app.depends_on.database = {
    condition: "service_healthy",
    required: true,
  };
  assert.equal(
    externalAssertionMap(appDependency).get(
      "app-has-no-bundled-database-dependency",
    ),
    false,
  );
});

test("external app and migrator retain the shared image, ordering, secrets, and hardening", () => {
  const mutations = [
    [
      "app-waits-for-migrate-completion",
      (config) => {
        delete config.services.app.depends_on.migrate;
      },
    ],
    [
      "migrate-is-one-shot",
      (config) => {
        config.services.migrate.restart = "always";
      },
    ],
    [
      "app-and-migrate-share-image",
      (config) => {
        config.services.migrate.image = "legivum:other";
      },
    ],
    [
      "app-is-published-on-loopback-only",
      (config) => {
        config.services.app.ports[0].host_ip = "0.0.0.0";
      },
    ],
    [
      "app-and-migrate-run-as-non-root",
      (config) => {
        config.services.migrate.user = "0";
      },
    ],
    [
      "app-and-migrate-root-filesystems-are-read-only",
      (config) => {
        config.services.migrate.read_only = false;
      },
    ],
    [
      "app-and-migrate-forbid-new-privileges",
      (config) => {
        config.services.migrate.security_opt = [];
      },
    ],
    [
      "app-and-migrate-drop-all-capabilities",
      (config) => {
        config.services.migrate.cap_drop = [];
      },
    ],
    [
      "app-and-migrate-have-bounded-tmpfs",
      (config) => {
        config.services.migrate.tmpfs = ["/tmp"];
      },
    ],
    [
      "secret-file-is-wired-to-services",
      (config) => {
        delete config.services.migrate.environment
          .ConnectionStrings__Database_FILE;
      },
    ],
  ];

  for (const [assertion, mutate] of mutations) {
    const config = externalDatabaseConfig();
    mutate(config);
    assert.equal(
      externalAssertionMap(config).get(assertion),
      false,
      `expected ${assertion} to reject the weakened model`,
    );
  }
});

test("the application must expose a container healthcheck", () => {
  const config = hardenedConfig();
  delete config.services.app.healthcheck;
  assert.equal(assertionMap(config).get("app-has-healthcheck"), false);
});

test("the app healthcheck must be the exact host probe command", () => {
  // A non-empty but wrong CMD (the classic `["CMD","true"]` no-op) must fail:
  // proving the assertion checks the exact command, not merely a present one.
  const trueCommand = hardenedConfig();
  trueCommand.services.app.healthcheck.test = ["CMD", "true"];
  assert.equal(assertionMap(trueCommand).get("app-has-healthcheck"), false);

  const missingFlag = hardenedConfig();
  missingFlag.services.app.healthcheck.test = [
    "CMD",
    "dotnet",
    "Legivum.Host.dll",
  ];
  assert.equal(assertionMap(missingFlag).get("app-has-healthcheck"), false);

  const shellForm = hardenedConfig();
  shellForm.services.app.healthcheck.test =
    "dotnet Legivum.Host.dll --health-check";
  assert.equal(assertionMap(shellForm).get("app-has-healthcheck"), false);

  const canonical = hardenedConfig();
  assert.equal(assertionMap(canonical).get("app-has-healthcheck"), true);
});

test("the app healthcheck must keep the exact bounded timing model", () => {
  const mutations = [
    (healthcheck) => {
      healthcheck.interval = "30s";
    },
    (healthcheck) => {
      healthcheck.timeout = "1s";
    },
    (healthcheck) => {
      healthcheck.retries = 3;
    },
    (healthcheck) => {
      healthcheck.start_period = "5s";
    },
    (healthcheck) => {
      delete healthcheck.retries;
    },
  ];
  for (const mutate of mutations) {
    const config = hardenedConfig();
    mutate(config.services.app.healthcheck);
    assert.equal(
      assertionMap(config).get("app-has-healthcheck"),
      false,
      "expected a mutated timing model to fail",
    );
  }
});

test("a published database port fails the loopback-only isolation", () => {
  const config = hardenedConfig();
  config.services.database.ports = [
    { host_ip: "0.0.0.0", target: 5432, published: "5432", protocol: "tcp" },
  ];
  assert.equal(assertionMap(config).get("database-is-not-published"), false);
});

test("a non-loopback application port fails the bind assertion", () => {
  const config = hardenedConfig();
  config.services.app.ports[0].host_ip = "0.0.0.0";
  assert.equal(
    assertionMap(config).get("app-is-published-on-loopback-only"),
    false,
  );
});

test("the app must depend on a successful one-shot migrate", () => {
  const config = hardenedConfig();
  config.services.app.depends_on.migrate.condition = "service_started";
  assert.equal(
    assertionMap(config).get("app-waits-for-migrate-completion"),
    false,
  );

  const restarting = hardenedConfig();
  restarting.services.migrate.restart = "always";
  assert.equal(assertionMap(restarting).get("migrate-is-one-shot"), false);
});

test("the migrate command must target the exact migrator artifact path", () => {
  const wrongPath = hardenedConfig();
  wrongPath.services.migrate.command = ["Legivum.Migrator.dll"];
  assert.equal(assertionMap(wrongPath).get("migrate-is-one-shot"), false);

  const extraArgument = hardenedConfig();
  extraArgument.services.migrate.command = [
    "migrator/Legivum.Migrator.dll",
    "--unexpected",
  ];
  assert.equal(assertionMap(extraArgument).get("migrate-is-one-shot"), false);

  const canonical = hardenedConfig();
  canonical.services.migrate.command = ["migrator/Legivum.Migrator.dll"];
  assert.equal(assertionMap(canonical).get("migrate-is-one-shot"), true);
});

test("host and migrator must share one immutable image", () => {
  const mismatched = hardenedConfig();
  mismatched.services.migrate.image = "legivum:other";
  assert.equal(
    assertionMap(mismatched).get("app-and-migrate-share-image"),
    false,
  );

  const floating = hardenedConfig();
  floating.services.app.image = "legivum:latest";
  floating.services.migrate.image = "legivum:latest";
  assert.equal(
    assertionMap(floating).get("app-and-migrate-share-image"),
    false,
  );
});

test("a shared digest-pinned image satisfies immutability", () => {
  const digest = `sha256:${"a".repeat(64)}`;

  const pinned = hardenedConfig();
  pinned.services.app.image = `ghcr.io/legivum/legivum@${digest}`;
  pinned.services.migrate.image = `ghcr.io/legivum/legivum@${digest}`;
  assert.equal(assertionMap(pinned).get("app-and-migrate-share-image"), true);

  const tagAndDigest = hardenedConfig();
  tagAndDigest.services.app.image = `ghcr.io/legivum/legivum:0.1.0@${digest}`;
  tagAndDigest.services.migrate.image = `ghcr.io/legivum/legivum:0.1.0@${digest}`;
  assert.equal(
    assertionMap(tagAndDigest).get("app-and-migrate-share-image"),
    true,
  );
});

test("floating, untagged, and malformed image references are rejected", () => {
  for (const image of [
    "legivum:latest",
    "ghcr.io/legivum/legivum",
    "ghcr.io/legivum/legivum:latest",
    "ghcr.io/legivum/legivum@sha256:tooshort",
    "ghcr.io/legivum/legivum@sha256:AAAABBBB",
    `ghcr.io/legivum/legivum@md5:${"a".repeat(64)}`,
  ]) {
    const config = hardenedConfig();
    config.services.app.image = image;
    config.services.migrate.image = image;
    assert.equal(
      assertionMap(config).get("app-and-migrate-share-image"),
      false,
      `expected ${image} to be rejected`,
    );
  }
});

test("dropped container hardening fails the matching assertion", () => {
  const noReadOnly = hardenedConfig();
  noReadOnly.services.app.read_only = false;
  assert.equal(
    assertionMap(noReadOnly).get("app-root-filesystem-is-read-only"),
    false,
  );

  const rootUser = hardenedConfig();
  rootUser.services.app.user = "0";
  assert.equal(assertionMap(rootUser).get("app-runs-as-non-root"), false);

  const keepsCaps = hardenedConfig();
  keepsCaps.services.app.cap_drop = ["NET_RAW"];
  assert.equal(
    assertionMap(keepsCaps).get("app-drops-all-capabilities"),
    false,
  );

  const privileged = hardenedConfig();
  privileged.services.app.security_opt = [];
  assert.equal(
    assertionMap(privileged).get("app-forbids-new-privileges"),
    false,
  );

  const unboundedTmpfs = hardenedConfig();
  unboundedTmpfs.services.app.tmpfs = ["/tmp"];
  assert.equal(
    assertionMap(unboundedTmpfs).get("app-has-bounded-tmpfs"),
    false,
  );
});

test("the database must retain a named volume", () => {
  const config = hardenedConfig();
  config.services.database.volumes = [
    { type: "bind", source: "/host/path", target: "/var/lib/postgresql" },
  ];
  assert.equal(assertionMap(config).get("database-uses-named-volume"), false);
});

test("the secret file must reach the app and migrator", () => {
  const config = hardenedConfig();
  delete config.services.app.environment.ConnectionStrings__Database_FILE;
  assert.equal(
    assertionMap(config).get("secret-file-is-wired-to-services"),
    false,
  );

  const noFile = hardenedConfig();
  delete noFile.secrets[SECRET_NAME].file;
  assert.equal(
    assertionMap(noFile).get("secret-is-sourced-from-a-file"),
    false,
  );
});

test("secret canary detection rejects a leaked value and accepts a clean render", () => {
  const canary = "S3cr3t-Canary-Value";
  const rendered = `services:\n  app:\n    image: legivum:0.0.0\n`;
  assert.equal(assertNoSecretCanary(rendered, canary), true);

  assert.throws(
    () => assertNoSecretCanary(`password: ${canary}\n`, canary),
    DeploymentContractError,
  );
  assert.throws(() => assertNoSecretCanary("", ""), DeploymentContractError);
});
