import { spawn } from "node:child_process";
import { randomBytes } from "node:crypto";
import { writeFile } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";

import {
  DeploymentContractError,
  assertRequiredRepositoryPaths,
  completeScenarioRun,
  createComposeProjectName,
  runBoundedProcess,
  withTemporaryDirectory,
} from "./contract.mjs";
import {
  assertHostIsDefaultEntrypoint,
  assertNoBuildTooling,
  assertRunsAsNonRoot,
  createImageBuildArguments,
  evaluateHttpSmoke,
  parseImageInspection,
} from "./image.mjs";
import { assertNoSecretCanary, evaluateComposeStructure } from "./compose.mjs";
import {
  parseHealthStatus,
  parseHostPortBindings,
  parseMigrationHistoryCount,
} from "./stack.mjs";

const scriptDirectory = path.dirname(fileURLToPath(import.meta.url));
const repositoryRoot = path.resolve(scriptDirectory, "../..");

const BUILD_TIMEOUT_MS = 15 * 60 * 1000;
const DOCKER_TIMEOUT_MS = 60 * 1000;
const COMPOSE_TIMEOUT_MS = 3 * 60 * 1000;
const READINESS_TIMEOUT_MS = 120 * 1000;
const RESTART_TIMEOUT_MS = 30 * 1000;
const STAGE_TIMEOUT_MS = 120 * 1000;
const POLL_INTERVAL_MS = 1000;
const READINESS_INTERVAL_MS = 1000;
const CONTAINER_PORT = "8080";
const SHELL_MARKER = '<div id="root">';
const HISTORY_QUERY =
  'SELECT count(*) FROM operations."__EFMigrationsHistory";';

async function docker(
  args,
  { timeoutMs = DOCKER_TIMEOUT_MS, env, allowFailure = false } = {},
) {
  const result = await runBoundedProcess("docker", args, {
    cwd: repositoryRoot,
    timeoutMs,
    ...(env === undefined ? {} : { env }),
  });
  if (!allowFailure && result.exitCode !== 0) {
    throw new DeploymentContractError(
      `docker ${args[0]} failed (${result.exitCode}): ${result.stderr.trim()}`,
    );
  }
  return result;
}

async function buildRuntimeImage(tag) {
  await docker(createImageBuildArguments({ contextPath: ".", tag }), {
    timeoutMs: BUILD_TIMEOUT_MS,
  });
}

async function inspectImage(tag) {
  const result = await docker(["image", "inspect", tag]);
  return parseImageInspection(result.stdout);
}

// Streams `docker export` into `tar -t` so only the (small) entry listing is
// buffered; the multi-hundred-megabyte filesystem tarball is never captured.
function exportContainerListing(container) {
  return new Promise((resolve, reject) => {
    const exporter = spawn("docker", ["export", container], {
      stdio: ["ignore", "pipe", "ignore"],
    });
    const lister = spawn("tar", ["--list"], {
      stdio: ["pipe", "pipe", "ignore"],
    });

    const entries = [];
    let capturedBytes = 0;
    const deadline = setTimeout(() => {
      exporter.kill("SIGKILL");
      lister.kill("SIGKILL");
      reject(
        new DeploymentContractError("Image export exceeded its deadline."),
      );
    }, DOCKER_TIMEOUT_MS);

    const fail = (error) => {
      clearTimeout(deadline);
      exporter.kill("SIGKILL");
      lister.kill("SIGKILL");
      reject(
        error instanceof DeploymentContractError
          ? error
          : new DeploymentContractError("Image export failed."),
      );
    };

    exporter.on("error", fail);
    lister.on("error", fail);
    exporter.stdout.on("error", () => {});
    exporter.stdout.pipe(lister.stdin);

    lister.stdout.on("data", (chunk) => {
      capturedBytes += chunk.length;
      if (capturedBytes > 8 * 1024 * 1024) {
        fail(new DeploymentContractError("Image listing exceeded 8 MiB."));
        return;
      }
      entries.push(chunk);
    });
    lister.once("exit", (code) => {
      clearTimeout(deadline);
      if (code === 0) {
        resolve(Buffer.concat(entries).toString("utf8"));
      } else {
        reject(new DeploymentContractError("Listing the image export failed."));
      }
    });
  });
}

async function listImageFiles(tag) {
  const container = (await docker(["create", tag])).stdout.trim();
  try {
    return await exportContainerListing(container);
  } finally {
    await docker(["rm", "--force", container]).catch(() => {});
  }
}

async function readMappedPort(container) {
  const result = await docker(["port", container, `${CONTAINER_PORT}/tcp`]);
  const match = result.stdout.match(/:(\d+)\s*$/m);
  if (match === null) {
    throw new DeploymentContractError(
      "The container did not publish a loopback port.",
    );
  }
  return Number.parseInt(match[1], 10);
}

async function probe(baseUrl, requestPath, method = "GET") {
  const response = await fetch(new URL(requestPath, baseUrl), { method });
  return {
    status: response.status,
    contentType: response.headers.get("content-type") ?? "",
    body: await response.text(),
  };
}

async function waitForLiveness(baseUrl, signal) {
  const deadline = Date.now() + READINESS_TIMEOUT_MS;
  while (Date.now() < deadline) {
    if (signal.aborted) {
      throw new DeploymentContractError("Container exited before readiness.");
    }
    try {
      const result = await probe(baseUrl, "/health/live");
      if (result.status === 200) {
        return;
      }
    } catch {
      // The container is still starting; retry until the deadline.
    }
    await new Promise((resolve) => setTimeout(resolve, READINESS_INTERVAL_MS));
  }
  throw new DeploymentContractError(
    "The container did not become live within the deadline.",
  );
}

async function smokeContainer(tag) {
  const container = (
    await docker([
      "run",
      "--detach",
      "--rm",
      "--publish",
      `127.0.0.1:0:${CONTAINER_PORT}`,
      "--env",
      "ConnectionStrings__Database=Host=127.0.0.1;Database=legivum_smoke",
      "--env",
      `ASPNETCORE_URLS=http://+:${CONTAINER_PORT}`,
      tag,
    ])
  ).stdout.trim();

  const controller = new AbortController();
  try {
    const port = await readMappedPort(container);
    const baseUrl = `http://127.0.0.1:${port}`;
    await waitForLiveness(baseUrl, controller.signal);

    const probes = [
      {
        name: "root-serves-shell",
        expectation: {
          status: 200,
          contentType: "text/html",
          containsShell: true,
          shellMarker: SHELL_MARKER,
        },
        response: await probe(baseUrl, "/"),
      },
      {
        name: "client-route-falls-back-to-shell",
        expectation: {
          status: 200,
          contentType: "text/html",
          containsShell: true,
          shellMarker: SHELL_MARKER,
        },
        response: await probe(baseUrl, "/missing-page"),
      },
      {
        name: "api-root-keeps-json",
        expectation: {
          status: 200,
          contentType: "application/json",
          containsShell: false,
          shellMarker: SHELL_MARKER,
        },
        response: await probe(baseUrl, "/api/v1"),
      },
      {
        name: "liveness-is-dependency-free",
        expectation: {
          status: 200,
          contentType: "application/json",
          containsShell: false,
          shellMarker: SHELL_MARKER,
        },
        response: await probe(baseUrl, "/health/live"),
      },
      {
        name: "missing-asset-is-not-shell",
        expectation: {
          status: 404,
          containsShell: false,
          shellMarker: SHELL_MARKER,
        },
        response: await probe(baseUrl, "/assets/missing.js"),
      },
      {
        name: "non-get-client-route-is-not-shell",
        expectation: {
          status: 404,
          containsShell: false,
          shellMarker: SHELL_MARKER,
        },
        response: await probe(baseUrl, "/missing-page", "POST"),
      },
    ];

    return evaluateHttpSmoke(probes);
  } finally {
    controller.abort();
    await docker(["stop", "--time", "10", container]).catch(() => {});
  }
}

async function renderComposeConfig({
  projectName,
  connectionSecretPath,
  passwordSecretPath,
  image,
  format,
  extraEnv = {},
}) {
  const args = [
    "compose",
    "--file",
    "compose.yaml",
    "--project-name",
    projectName,
    "config",
  ];
  if (format !== null) {
    args.push("--format", format);
  }
  const result = await docker(args, {
    env: {
      ...process.env,
      ConnectionStrings__Database_FILE: connectionSecretPath,
      LEGIVUM_DB_PASSWORD_FILE: passwordSecretPath,
      LEGIVUM_IMAGE: image,
      LEGIVUM_APP_PORT: "8080",
      ...extraEnv,
    },
  });
  return result.stdout;
}

// Validates the rendered Compose model without starting containers. The
// fresh-install HTTP and restart smoke is deferred to a later step; here we
// only prove the structural hardening contract and that the secret value never
// reaches a rendered artifact.
async function validateComposeConfig(image) {
  return withTemporaryDirectory(
    "legivum-compose-secret-",
    async (directory) => {
      const canary = `legivum-canary-${randomBytes(24).toString("hex")}`;
      const connectionSecretPath = path.join(directory, "database-connection");
      const passwordSecretPath = path.join(directory, "database-password");
      await writeFile(
        connectionSecretPath,
        `Host=database;Username=legivum;Password=${canary}\n`,
        { encoding: "utf8", mode: 0o600 },
      );
      await writeFile(passwordSecretPath, `${canary}\n`, {
        encoding: "utf8",
        mode: 0o600,
      });

      const projectName = createComposeProjectName({
        date: new Date(),
        processId: process.pid,
        entropy: randomBytes(4).toString("hex"),
      });

      const renderArguments = {
        projectName,
        connectionSecretPath,
        passwordSecretPath,
        image,
      };
      const jsonRender = await renderComposeConfig({
        ...renderArguments,
        format: "json",
      });
      const textRender = await renderComposeConfig({
        ...renderArguments,
        format: null,
      });

      assertNoSecretCanary(jsonRender, canary);
      assertNoSecretCanary(textRender, canary);

      const model = parseComposeModel(jsonRender);
      const structure = evaluateComposeStructure(model);

      // A hostile bind override must not move the application off loopback:
      // the model publishes on 127.0.0.1 with no LAN/public bind option.
      const hostileRender = await renderComposeConfig({
        ...renderArguments,
        format: "json",
        extraEnv: { LEGIVUM_APP_BIND: "0.0.0.0" },
      });
      const hostileModel = parseComposeModel(hostileRender);
      const hostilePorts = hostileModel.services?.app?.ports ?? [];
      const bindIsPinned =
        hostilePorts.length > 0 &&
        hostilePorts.every((port) => port.host_ip === "127.0.0.1");

      return [
        ...structure,
        { name: "app-bind-ignores-hostile-override", passed: bindIsPinned },
      ];
    },
  );
}

function parseComposeModel(rendered) {
  try {
    return JSON.parse(rendered);
  } catch {
    throw new DeploymentContractError(
      "The rendered compose config is not valid JSON.",
    );
  }
}

// ---------------------------------------------------------------------------
// Real Compose stack smoke.
//
// The scenarios below bring the hardened `compose.yaml` up with real
// containers and prove the fresh-install ordering, restart/volume
// persistence, idempotent re-migration and the unmigrated/failed-migrator
// negatives. Every wait is deadline- and poll-bounded, every run uses a
// unique project name plus ephemeral secret files, and a `finally` block
// tears the stack (and its volume) down regardless of the outcome.
// ---------------------------------------------------------------------------

function sleep(milliseconds) {
  return new Promise((resolve) => setTimeout(resolve, milliseconds));
}

function composeArgs(projectName, args) {
  return [
    "compose",
    "--file",
    "compose.yaml",
    "--project-name",
    projectName,
    ...args,
  ];
}

function compose(projectName, args, { env, timeoutMs = COMPOSE_TIMEOUT_MS, allowFailure = false } = {}) {
  return docker(composeArgs(projectName, args), { timeoutMs, env, allowFailure });
}

function uniqueProjectName() {
  return createComposeProjectName({
    date: new Date(),
    processId: process.pid,
    entropy: randomBytes(6).toString("hex"),
  });
}

function stackEnvironment({ image, connectionSecretPath, passwordSecretPath }) {
  return {
    ...process.env,
    LEGIVUM_IMAGE: image,
    ConnectionStrings__Database_FILE: connectionSecretPath,
    LEGIVUM_DB_PASSWORD_FILE: passwordSecretPath,
    // An ephemeral loopback port keeps parallel runs from colliding.
    LEGIVUM_APP_PORT: "0",
  };
}

// Writes the ephemeral secret files. The PostgreSQL password is the canary;
// the connection string reuses it unless a deliberately wrong password is
// requested to exercise the failed-migrator negative.
async function writeStackSecrets(directory, { canary, connectionPassword }) {
  const connectionSecretPath = path.join(directory, "database-connection");
  const passwordSecretPath = path.join(directory, "database-password");
  const password = connectionPassword ?? canary;
  // Compose bind-mounts file secrets with the host mode preserved, so the
  // non-root application/migrator (uid 1654) must be able to read them. The
  // files live inside a private 0700 temporary directory that is removed on
  // completion, so a world-readable mode does not widen exposure.
  await writeFile(
    connectionSecretPath,
    `Host=database;Port=5432;Database=legivum;Username=legivum;Password=${password};Timeout=10`,
    { encoding: "utf8", mode: 0o644 },
  );
  await writeFile(passwordSecretPath, canary, {
    encoding: "utf8",
    mode: 0o644,
  });
  return { connectionSecretPath, passwordSecretPath };
}

async function serviceContainerId(projectName, service, env) {
  const result = await compose(projectName, ["ps", "--all", "--quiet", service], {
    env,
    allowFailure: true,
  });
  return (
    result.stdout
      .trim()
      .split(/\r?\n/)
      .filter(Boolean)
      .at(-1) ?? ""
  );
}

async function inspectContainer(container) {
  return (await docker(["inspect", container])).stdout;
}

async function inspectExitCode(container) {
  const result = await docker([
    "inspect",
    "--format",
    "{{.State.ExitCode}}",
    container,
  ]);
  return Number.parseInt(result.stdout.trim(), 10);
}

async function waitForHealthy(projectName, service, env, timeoutMs) {
  const deadline = Date.now() + timeoutMs;
  let lastStatus = "unknown";
  while (Date.now() < deadline) {
    const id = await serviceContainerId(projectName, service, env);
    if (id.length > 0) {
      const health = parseHealthStatus(await inspectContainer(id));
      if (!health.hasHealthcheck) {
        throw new DeploymentContractError(
          `Service ${service} exposes no healthcheck to report readiness.`,
        );
      }
      lastStatus = health.status;
      if (health.status === "healthy") {
        return id;
      }
    }
    await sleep(POLL_INTERVAL_MS);
  }
  throw new DeploymentContractError(
    `Service ${service} did not become healthy within its deadline (last status: ${lastStatus}).`,
  );
}

async function waitForRunning(projectName, service, env, timeoutMs) {
  const deadline = Date.now() + timeoutMs;
  while (Date.now() < deadline) {
    const id = await serviceContainerId(projectName, service, env);
    if (id.length > 0 && parseHealthStatus(await inspectContainer(id)).running) {
      return id;
    }
    await sleep(POLL_INTERVAL_MS);
  }
  throw new DeploymentContractError(
    `Service ${service} did not start within its deadline.`,
  );
}

async function waitForExit(projectName, service, env, timeoutMs) {
  const deadline = Date.now() + timeoutMs;
  while (Date.now() < deadline) {
    const id = await serviceContainerId(projectName, service, env);
    if (id.length > 0 && !parseHealthStatus(await inspectContainer(id)).running) {
      return { id, exitCode: await inspectExitCode(id) };
    }
    await sleep(POLL_INTERVAL_MS);
  }
  throw new DeploymentContractError(
    `Service ${service} did not exit within its deadline.`,
  );
}

async function appBaseUrl(projectName, env) {
  const result = await compose(projectName, ["port", "app", CONTAINER_PORT], {
    env,
  });
  const match = result.stdout.match(/:(\d+)\s*$/m);
  if (match === null) {
    throw new DeploymentContractError(
      "The application service did not publish a loopback port.",
    );
  }
  return `http://127.0.0.1:${match[1]}`;
}

async function readMigrationHistoryCount(projectName, env) {
  const result = await compose(
    projectName,
    [
      "exec",
      "--no-TTY",
      "database",
      "psql",
      "--username",
      "legivum",
      "--dbname",
      "legivum",
      "--tuples-only",
      "--no-align",
      "--command",
      HISTORY_QUERY,
    ],
    { env },
  );
  return parseMigrationHistoryCount(result.stdout);
}

// Collects the container logs and inspection so a single canary scan can prove
// the secret value never surfaces in an operator-visible artifact.
async function collectStackDisclosure(projectName, env, containerIds) {
  const logs = await compose(
    projectName,
    ["logs", "--no-color", "--no-log-prefix"],
    { env, allowFailure: true },
  );
  let combined = `${logs.stdout}${logs.stderr}`;
  for (const id of containerIds) {
    if (id.length > 0) {
      combined += await inspectContainer(id);
    }
  }
  return combined;
}

async function probeStack(baseUrl) {
  const shellExpectation = {
    status: 200,
    contentType: "text/html",
    containsShell: true,
    shellMarker: SHELL_MARKER,
  };
  const jsonExpectation = {
    status: 200,
    contentType: "application/json",
    containsShell: false,
    shellMarker: SHELL_MARKER,
  };
  const notFound = {
    status: 404,
    containsShell: false,
    shellMarker: SHELL_MARKER,
  };

  const probes = [
    {
      name: "stack-readiness-is-200",
      expectation: jsonExpectation,
      response: await probe(baseUrl, "/health/ready"),
    },
    {
      name: "stack-liveness-is-200",
      expectation: jsonExpectation,
      response: await probe(baseUrl, "/health/live"),
    },
    {
      name: "stack-root-serves-shell",
      expectation: shellExpectation,
      response: await probe(baseUrl, "/"),
    },
    {
      name: "stack-client-route-falls-back-to-shell",
      expectation: shellExpectation,
      response: await probe(baseUrl, "/missing-page"),
    },
    {
      name: "stack-api-root-keeps-json",
      expectation: jsonExpectation,
      response: await probe(baseUrl, "/api/v1"),
    },
    {
      name: "stack-openapi-keeps-json",
      expectation: jsonExpectation,
      response: await probe(baseUrl, "/openapi/v1.json"),
    },
    {
      name: "stack-reserved-health-unknown-is-404",
      expectation: notFound,
      response: await probe(baseUrl, "/health/unknown"),
    },
    {
      name: "stack-missing-asset-is-404",
      expectation: notFound,
      response: await probe(baseUrl, "/assets/missing.js"),
    },
    {
      name: "stack-non-get-client-route-is-404",
      expectation: notFound,
      response: await probe(baseUrl, "/missing-page", "POST"),
    },
  ];

  return evaluateHttpSmoke(probes);
}

// Fresh install → ordered startup → HTTP surface → network isolation →
// restart re-readiness → named-volume persistence → idempotent re-migration.
async function freshInstallScenario(image) {
  return withTemporaryDirectory("legivum-stack-fresh-", async (directory) => {
    const canary = `legivum-canary-${randomBytes(24).toString("hex")}`;
    const secrets = await writeStackSecrets(directory, { canary });
    const env = stackEnvironment({ image, ...secrets });
    const projectName = uniqueProjectName();
    const assertions = [];
    try {
      await compose(projectName, ["up", "--detach"], { env });

      const databaseId = await waitForHealthy(
        projectName,
        "database",
        env,
        READINESS_TIMEOUT_MS,
      );
      assertions.push({ name: "database-becomes-healthy", passed: true });

      const migrate = await waitForExit(
        projectName,
        "migrate",
        env,
        STAGE_TIMEOUT_MS,
      );
      assertions.push({
        name: "migrate-completes-successfully",
        passed: migrate.exitCode === 0,
      });

      const appId = await waitForHealthy(
        projectName,
        "app",
        env,
        READINESS_TIMEOUT_MS,
      );
      assertions.push({ name: "app-reports-healthy", passed: true });

      assertions.push(...(await probeStack(await appBaseUrl(projectName, env))));

      const databaseBindings = parseHostPortBindings(
        await inspectContainer(databaseId),
      );
      assertions.push({
        name: "database-has-no-host-port",
        passed: databaseBindings.length === 0,
      });

      const appBindings = parseHostPortBindings(await inspectContainer(appId));
      assertions.push({
        name: "app-runtime-binding-is-loopback-only",
        passed:
          appBindings.length > 0 &&
          appBindings.every((binding) => binding.hostIp === "127.0.0.1"),
      });

      const historyBefore = await readMigrationHistoryCount(projectName, env);
      assertions.push({
        name: "migration-history-is-recorded",
        passed: historyBefore >= 1,
      });

      const disclosure = await collectStackDisclosure(projectName, env, [
        databaseId,
        migrate.id,
        appId,
      ]);
      assertions.push({
        name: "secret-canary-stays-out-of-logs-and-inspect",
        passed: !disclosure.includes(canary),
      });

      // Bounded restart re-readiness.
      await compose(projectName, ["restart", "app"], { env });
      await waitForHealthy(projectName, "app", env, RESTART_TIMEOUT_MS);
      const restart = await probe(
        await appBaseUrl(projectName, env),
        "/health/ready",
      );
      assertions.push({
        name: "app-recovers-within-restart-budget",
        passed: restart.status === 200,
      });

      // Replace every container while keeping the data volume, then migrate
      // again: this proves named-volume persistence and idempotent migration.
      await compose(projectName, ["down", "--remove-orphans", "--timeout", "10"], {
        env,
      });
      await compose(projectName, ["up", "--detach"], { env });
      await waitForHealthy(projectName, "database", env, READINESS_TIMEOUT_MS);
      const secondMigrate = await waitForExit(
        projectName,
        "migrate",
        env,
        STAGE_TIMEOUT_MS,
      );
      assertions.push({
        name: "second-migration-completes-successfully",
        passed: secondMigrate.exitCode === 0,
      });
      await waitForHealthy(projectName, "app", env, READINESS_TIMEOUT_MS);
      const historyAfter = await readMigrationHistoryCount(projectName, env);
      assertions.push({
        name: "second-migration-is-idempotent",
        passed: historyAfter === historyBefore,
      });
      const reuse = await probe(
        await appBaseUrl(projectName, env),
        "/health/ready",
      );
      assertions.push({
        name: "app-is-ready-after-volume-reuse",
        passed: reuse.status === 200,
      });

      return assertions;
    } finally {
      await composeDown(projectName, env);
    }
  });
}

// Unmigrated database: liveness stays 200 while readiness is a detail-free 503.
async function unmigratedReadinessScenario(image) {
  return withTemporaryDirectory(
    "legivum-stack-unmigrated-",
    async (directory) => {
      const canary = `legivum-canary-${randomBytes(24).toString("hex")}`;
      const secrets = await writeStackSecrets(directory, { canary });
      const env = stackEnvironment({ image, ...secrets });
      const projectName = uniqueProjectName();
      const assertions = [];
      try {
        // Start the database and the app but never the migrator.
        await compose(projectName, ["up", "--detach", "--no-deps", "database"], {
          env,
        });
        await waitForHealthy(projectName, "database", env, READINESS_TIMEOUT_MS);
        await compose(projectName, ["up", "--detach", "--no-deps", "app"], {
          env,
        });
        await waitForRunning(projectName, "app", env, READINESS_TIMEOUT_MS);

        // The app never reports healthy while unmigrated, so wait for its HTTP
        // port to accept connections (liveness) before probing readiness.
        const baseUrl = await appBaseUrl(projectName, env);
        const controller = new AbortController();
        await waitForLiveness(baseUrl, controller.signal);
        const live = await probe(baseUrl, "/health/live");
        const ready = await probe(baseUrl, "/health/ready");
        assertions.push({
          name: "unmigrated-liveness-stays-200",
          passed: live.status === 200,
        });
        assertions.push({
          name: "unmigrated-readiness-is-503",
          passed: ready.status === 503,
        });
        assertions.push({
          name: "unmigrated-readiness-is-sanitized",
          passed:
            ready.body === '{"status":"unhealthy"}' &&
            !ready.body.includes(canary),
        });
        return assertions;
      } finally {
        await composeDown(projectName, env);
      }
    },
  );
}

// Failed migrator: the one-shot migration fails against a reachable database
// with the wrong credential, and the application must refuse to start.
async function failedMigratorScenario(image) {
  return withTemporaryDirectory("legivum-stack-failed-", async (directory) => {
    const canary = `legivum-canary-${randomBytes(24).toString("hex")}`;
    const secrets = await writeStackSecrets(directory, {
      canary,
      connectionPassword: "deliberately-invalid-password",
    });
    const env = stackEnvironment({ image, ...secrets });
    const projectName = uniqueProjectName();
    const assertions = [];
    try {
      await compose(projectName, ["up", "--detach", "--no-deps", "database"], {
        env,
      });
      await waitForHealthy(projectName, "database", env, READINESS_TIMEOUT_MS);

      await compose(projectName, ["up", "--detach", "migrate"], {
        env,
        allowFailure: true,
      });
      const migrate = await waitForExit(
        projectName,
        "migrate",
        env,
        STAGE_TIMEOUT_MS,
      );
      assertions.push({
        name: "failed-migrator-exits-non-zero",
        passed: migrate.exitCode !== 0,
      });

      const appStart = await compose(projectName, ["up", "--detach", "app"], {
        env,
        allowFailure: true,
      });
      const appId = await serviceContainerId(projectName, "app", env);
      const appRunning =
        appId.length > 0 &&
        parseHealthStatus(await inspectContainer(appId)).running;
      assertions.push({
        name: "app-refuses-to-start-after-failed-migrator",
        passed: appStart.exitCode !== 0 && !appRunning,
      });

      const disclosure = await collectStackDisclosure(
        projectName,
        env,
        [migrate.id, appId].filter((id) => id.length > 0),
      );
      assertions.push({
        name: "failed-scenario-keeps-secret-canary-hidden",
        passed: !disclosure.includes(canary),
      });
      return assertions;
    } finally {
      await composeDown(projectName, env);
    }
  });
}

async function composeDown(projectName, env) {
  await compose(
    projectName,
    ["down", "--volumes", "--remove-orphans", "--timeout", "10"],
    { env, allowFailure: true },
  ).catch(() => {});
}

async function run() {
  await assertRequiredRepositoryPaths(repositoryRoot, [
    "Dockerfile",
    ".dockerignore",
    "compose.yaml",
  ]);

  const tag = `legivum-smoke:${randomBytes(6).toString("hex")}`;
  await buildRuntimeImage(tag);
  try {
    const inspection = await inspectImage(tag);
    const user = assertRunsAsNonRoot(inspection.user);
    assertHostIsDefaultEntrypoint(inspection);
    assertNoBuildTooling(await listImageFiles(tag));

    const inspectionAssertions = [
      { name: "runtime-user-is-non-root", passed: user.length > 0 },
      {
        name: "image-reports-architecture",
        passed: inspection.architecture.length > 0,
      },
    ];
    const composeAssertions = await validateComposeConfig(tag);
    const smokeAssertions = await smokeContainer(tag);
    const freshInstallAssertions = await freshInstallScenario(tag);
    const unmigratedAssertions = await unmigratedReadinessScenario(tag);
    const failedMigratorAssertions = await failedMigratorScenario(tag);

    completeScenarioRun([
      ...inspectionAssertions,
      ...composeAssertions,
      ...smokeAssertions,
      ...freshInstallAssertions,
      ...unmigratedAssertions,
      ...failedMigratorAssertions,
    ]);
  } finally {
    await docker(["image", "rm", "--force", tag]).catch(() => {});
  }
}

try {
  await run();
} catch (error) {
  const message =
    error instanceof DeploymentContractError
      ? error.message
      : "Deployment smoke failed unexpectedly.";
  process.stderr.write(`${message}\n`);
  process.exitCode = 1;
}
