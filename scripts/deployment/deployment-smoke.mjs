import { spawn } from "node:child_process";
import { randomBytes } from "node:crypto";
import { writeFile } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";

import {
  DeploymentContractError,
  assertCleanTeardown,
  assertRequiredRepositoryPaths,
  combineFailures,
  completeScenarioRun,
  countLeftoverLines,
  createComposeProjectName,
  requireProcessSuccess,
  runBoundedProcess,
  summarizeProcessResult,
  withTemporaryDirectory,
} from "./contract.mjs";
import { createSecretRegistry } from "./secrets.mjs";
import {
  decodeJsonBody,
  formatCookieHeader,
  parseSetCookies,
  parseSetupLink,
  selectCookie,
  sendHttp,
} from "./lifecycle.mjs";
import {
  DATA_PROTECTION_KEY_DIRECTORY,
  RUNTIME_OWNER_UID,
  assertDataProtectionKeyDirectory,
  assertHostIsDefaultEntrypoint,
  assertImageLicenseLabel,
  assertLicenseBundle,
  assertManagementArtifact,
  assertNoBuildTooling,
  createDirectoryOwnerArguments,
  evaluateImageSize,
  parseDirectoryOwnerUid,
  parseUnpackedImageSize,
  assertRunsAsNonRoot,
  createImageBuildArguments,
  createImageFootprintArguments,
  evaluateHttpSmoke,
  parseImageInspection,
} from "./image.mjs";
import { assertTailwindCssBanner } from "./inventory.mjs";
import {
  assertNoSecretCanary,
  evaluateComposeStructure,
  evaluateExternalDatabaseComposeStructure,
} from "./compose.mjs";
import {
  Deadline,
  fetchWithTimeout,
  pollWithDeadline,
  runWithinDeadline,
} from "./deadline.mjs";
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
} from "./stack.mjs";

const scriptDirectory = path.dirname(fileURLToPath(import.meta.url));
const repositoryRoot = path.resolve(scriptDirectory, "../..");

const BUILD_TIMEOUT_MS = 15 * 60 * 1000;
const DOCKER_TIMEOUT_MS = 60 * 1000;
const COMPOSE_TIMEOUT_MS = 3 * 60 * 1000;
const READINESS_TIMEOUT_MS = 120 * 1000;
const RESTART_TIMEOUT_MS = 30 * 1000;
const STAGE_TIMEOUT_MS = 120 * 1000;
// The unmigrated app healthcheck only flips to `unhealthy` after its start
// period (40s) plus the failing retries (12 × 5s); allow headroom past that.
const HEALTH_STATE_TIMEOUT_MS = 150 * 1000;
const POLL_INTERVAL_MS = 1000;
const READINESS_INTERVAL_MS = 1000;
// Bounds a single HTTP probe so a hung connection cannot outlast its budget.
const PROBE_TIMEOUT_MS = 10 * 1000;
const CONTAINER_PORT = "8080";
const EXTERNAL_COMPOSE_FILE = "compose.external-db.yaml";
const EXTERNAL_DATABASE_RUN_LABEL =
  "com.legivum.smoke.external-database";
const EXTERNAL_DATABASE_OWNER_LABEL = "com.legivum.smoke.owner";
const SHELL_MARKER = '<div id="root">';
const HISTORY_QUERY =
  'SELECT count(*) FROM operations."__EFMigrationsHistory";';

// First-administrator lifecycle contract surface.
const SESSION_COOKIE_NAME = "legivum_session";
const ANTIFORGERY_COOKIE_NAME = "legivum_antiforgery";
const CSRF_HEADER_NAME = "X-CSRF-Token";
// A deterministic synthetic administrator username (3–64 chars, normalizes to
// itself); the password is registry-minted, never a literal.
const LIFECYCLE_USERNAME = "lifecycleadmin";
const DATA_PROTECTION_VOLUME_SUFFIX = "data-protection-keys";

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
    // Never surface raw stderr/stdout: they can carry the secret canary or an
    // absolute path. Only the non-secret subcommand and exit code are reported.
    throw new DeploymentContractError(summarizeProcessResult(args[0], result));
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

// Measures unpacked filesystem bytes inside the image. `docker image inspect`
// is not usable here: under Docker 29's containerd store it reports compressed
// content, so the number is not comparable with the recorded baseline.
async function measureImageFootprint(tag) {
  const result = await docker(createImageFootprintArguments(tag));
  return parseUnpackedImageSize(result.stdout);
}

// Reads the numeric owner of the pre-created key directory inside the image so
// a fresh named volume mounted there inherits the shipped non-root ownership.
async function measureKeyDirectoryOwner(tag) {
  const result = await docker(
    createDirectoryOwnerArguments(tag, `/${DATA_PROTECTION_KEY_DIRECTORY}`),
  );
  return parseDirectoryOwnerUid(result.stdout);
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

async function probe(
  baseUrl,
  requestPath,
  { method = "GET", timeoutMs = PROBE_TIMEOUT_MS } = {},
) {
  const response = await fetchWithTimeout(new URL(requestPath, baseUrl), {
    method,
    timeoutMs,
  });
  return {
    status: response.status,
    contentType: response.headers.get("content-type") ?? "",
    body: await response.text(),
  };
}

async function waitForLiveness(baseUrl, deadline, signal) {
  return pollWithDeadline({
    deadline,
    intervalMs: READINESS_INTERVAL_MS,
    sleep,
    attempt: async () => {
      if (signal?.aborted) {
        throw new DeploymentContractError("Container exited before readiness.");
      }
      try {
        const result = await probe(baseUrl, "/health/live", {
          timeoutMs: deadline.timeoutFor(PROBE_TIMEOUT_MS),
        });
        if (result.status === 200) {
          return { done: true, value: undefined };
        }
      } catch {
        // The container is still starting; retry until the deadline.
      }
      return { done: false };
    },
    onTimeout: () =>
      new DeploymentContractError(
        "The container did not become live within the deadline.",
      ),
  });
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
    await waitForLiveness(
      baseUrl,
      Deadline.after(READINESS_TIMEOUT_MS),
      controller.signal,
    );

    const rootResponse = await probe(baseUrl, "/");
    const stylesheetPath = rootResponse.body.match(
      /href="(\/assets\/[A-Za-z0-9._-]+\.css)"/,
    )?.[1];
    if (stylesheetPath === undefined) {
      throw new DeploymentContractError(
        "The production shell does not reference a bounded CSS asset.",
      );
    }
    const stylesheet = await probe(baseUrl, stylesheetPath);
    if (
      stylesheet.status !== 200 ||
      !stylesheet.contentType.startsWith("text/css")
    ) {
      throw new DeploymentContractError(
        "The production stylesheet could not be verified.",
      );
    }
    assertTailwindCssBanner(stylesheet.body);

    const probes = [
      {
        name: "root-serves-shell",
        expectation: {
          status: 200,
          contentType: "text/html",
          containsShell: true,
          shellMarker: SHELL_MARKER,
        },
        response: rootResponse,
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
        response: await probe(baseUrl, "/missing-page", { method: "POST" }),
      },
    ];

    return [
      ...evaluateHttpSmoke(probes),
      { name: "tailwind-license-banner-is-preserved", passed: true },
    ];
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
  composeFiles = ["compose.yaml"],
  profiles = [],
}) {
  const args = ["compose"];
  for (const composeFile of composeFiles) {
    args.push("--file", composeFile);
  }
  for (const profile of profiles) {
    args.push("--profile", profile);
  }
  args.push("--project-name", projectName, "config");
  if (format !== null) {
    args.push("--format", format);
  }
  const env = {
    ...process.env,
    ConnectionStrings__Database_FILE: connectionSecretPath,
    LEGIVUM_IMAGE: image,
    LEGIVUM_APP_PORT: "8080",
    ...extraEnv,
  };
  if (passwordSecretPath === null) {
    delete env.LEGIVUM_DB_PASSWORD_FILE;
  } else {
    env.LEGIVUM_DB_PASSWORD_FILE = passwordSecretPath;
  }
  const result = await docker(args, {
    env,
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
      // Default `up` render: the admin one-shot service is profile-gated and
      // must NOT appear here. The full structural contract (which includes the
      // admin service) is evaluated against the profile-enabled render below.
      const jsonRender = await renderComposeConfig({
        ...renderArguments,
        format: "json",
      });
      const textRender = await renderComposeConfig({
        ...renderArguments,
        format: null,
      });
      const adminJsonRender = await renderComposeConfig({
        ...renderArguments,
        format: "json",
        profiles: ["admin"],
      });
      const adminTextRender = await renderComposeConfig({
        ...renderArguments,
        format: null,
        profiles: ["admin"],
      });

      assertNoSecretCanary(jsonRender, canary);
      assertNoSecretCanary(textRender, canary);
      assertNoSecretCanary(adminJsonRender, canary);
      assertNoSecretCanary(adminTextRender, canary);

      const defaultModel = parseComposeModel(jsonRender);
      const structure = evaluateComposeStructure(
        parseComposeModel(adminJsonRender),
      );

      // The supported external-PostgreSQL entrypoint must render without the
      // bundled database password setting and must not retain a database
      // service or dependency. It reuses the same hardened app/migrator model.
      const externalRenderArguments = {
        projectName,
        connectionSecretPath,
        passwordSecretPath: null,
        image,
        composeFiles: ["compose.external-db.yaml"],
      };
      const externalJsonRender = await renderComposeConfig({
        ...externalRenderArguments,
        format: "json",
      });
      const externalTextRender = await renderComposeConfig({
        ...externalRenderArguments,
        format: null,
      });
      const externalAdminJsonRender = await renderComposeConfig({
        ...externalRenderArguments,
        format: "json",
        profiles: ["admin"],
      });
      assertNoSecretCanary(externalJsonRender, canary);
      assertNoSecretCanary(externalTextRender, canary);
      assertNoSecretCanary(externalAdminJsonRender, canary);
      const externalDefaultModel = parseComposeModel(externalJsonRender);
      const externalStructure = evaluateExternalDatabaseComposeStructure(
        parseComposeModel(externalAdminJsonRender),
      ).map((assertion) => ({
        name: `external-${assertion.name}`,
        passed: assertion.passed,
      }));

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
        ...externalStructure,
        { name: "app-bind-ignores-hostile-override", passed: bindIsPinned },
        {
          // Opt-in proof: without its profile the admin service must not be part
          // of the default `docker compose up` set in either topology.
          name: "admin-is-absent-without-profile",
          passed:
            !Object.hasOwn(defaultModel.services ?? {}, "admin") &&
            !Object.hasOwn(externalDefaultModel.services ?? {}, "admin"),
        },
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

function composeArgs(projectName, args, composeFile = "compose.yaml") {
  return [
    "compose",
    "--file",
    composeFile,
    "--project-name",
    projectName,
    ...args,
  ];
}

function compose(
  projectName,
  args,
  {
    env,
    timeoutMs = COMPOSE_TIMEOUT_MS,
    allowFailure = false,
    composeFile = "compose.yaml",
  } = {},
) {
  return docker(composeArgs(projectName, args, composeFile), {
    timeoutMs,
    env,
    allowFailure,
  });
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

function externalStackEnvironment({ image, connectionSecretPath }) {
  const env = {
    ...process.env,
    LEGIVUM_IMAGE: image,
    ConnectionStrings__Database_FILE: connectionSecretPath,
    LEGIVUM_APP_PORT: "0",
  };
  delete env.LEGIVUM_DB_PASSWORD_FILE;
  return env;
}

// Writes the ephemeral secret files. The PostgreSQL password is the canary;
// the connection string reuses it unless a deliberately wrong password is
// requested to exercise the failed-migrator negative.
async function writeStackSecrets(
  directory,
  { canary, connectionPassword, databaseHost = "database" },
) {
  const connectionSecretPath = path.join(directory, "database-connection");
  const passwordSecretPath = path.join(directory, "database-password");
  const password = connectionPassword ?? canary;
  // Compose bind-mounts file secrets with the host mode preserved, so the
  // non-root application/migrator (uid 1654) must be able to read them. The
  // files live inside a private 0700 temporary directory that is removed on
  // completion, so a world-readable mode does not widen exposure.
  await writeFile(
    connectionSecretPath,
    `Host=${databaseHost};Port=5432;Database=legivum;Username=legivum;Password=${password};Timeout=10`,
    { encoding: "utf8", mode: 0o644 },
  );
  await writeFile(passwordSecretPath, canary, {
    encoding: "utf8",
    mode: 0o644,
  });
  return { connectionSecretPath, passwordSecretPath };
}

async function serviceContainerId(
  projectName,
  service,
  env,
  timeoutMs,
  composeFile = "compose.yaml",
) {
  const result = await compose(
    projectName,
    ["ps", "--all", "--quiet", service],
    {
      env,
      allowFailure: true,
      composeFile,
      ...(timeoutMs === undefined ? {} : { timeoutMs }),
    },
  );
  return parseServiceContainerId(result);
}

async function inspectContainer(container, timeoutMs) {
  return (
    await docker(["inspect", container], {
      ...(timeoutMs === undefined ? {} : { timeoutMs }),
    })
  ).stdout;
}

async function inspectExitCode(container, timeoutMs) {
  const result = await docker(
    ["inspect", "--format", "{{.State.ExitCode}}", container],
    { ...(timeoutMs === undefined ? {} : { timeoutMs }) },
  );
  return Number.parseInt(result.stdout.trim(), 10);
}

async function waitForContainerHealthy(container, deadline) {
  let lastStatus = "unknown";
  return pollWithDeadline({
    deadline,
    intervalMs: POLL_INTERVAL_MS,
    sleep,
    attempt: async () => {
      const health = parseHealthStatus(
        await inspectContainer(
          container,
          deadline.timeoutFor(DOCKER_TIMEOUT_MS),
        ),
      );
      if (!health.hasHealthcheck) {
        throw new DeploymentContractError(
          "The external database exposes no healthcheck.",
        );
      }
      lastStatus = health.status;
      return health.status === "healthy"
        ? { done: true, value: container }
        : { done: false };
    },
    onTimeout: () =>
      new DeploymentContractError(
        `The external database did not report healthy within its deadline (last status: ${lastStatus}).`,
      ),
  });
}

// Polls the reported Docker health of a service until it matches `targetStatus`
// (e.g. "healthy" or "unhealthy"). Every docker/compose/inspect call draws its
// timeout from the shared deadline so no single call outlasts the budget, and
// the deadline is rechecked after each poll's I/O.
async function waitForHealthState(
  projectName,
  service,
  env,
  deadline,
  targetStatus,
  composeFile = "compose.yaml",
) {
  let lastStatus = "unknown";
  return pollWithDeadline({
    deadline,
    intervalMs: POLL_INTERVAL_MS,
    sleep,
    attempt: async () => {
      const id = await serviceContainerId(
        projectName,
        service,
        env,
        deadline.timeoutFor(DOCKER_TIMEOUT_MS),
        composeFile,
      );
      if (id.length > 0) {
        const health = parseHealthStatus(
          await inspectContainer(id, deadline.timeoutFor(DOCKER_TIMEOUT_MS)),
        );
        if (!health.hasHealthcheck) {
          throw new DeploymentContractError(
            `Service ${service} exposes no healthcheck to report readiness.`,
          );
        }
        lastStatus = health.status;
        if (health.status === targetStatus) {
          return { done: true, value: id };
        }
      }
      return { done: false };
    },
    onTimeout: () =>
      new DeploymentContractError(
        `Service ${service} did not report ${targetStatus} within its deadline (last status: ${lastStatus}).`,
      ),
  });
}

function waitForHealthy(
  projectName,
  service,
  env,
  deadline,
  composeFile = "compose.yaml",
) {
  return waitForHealthState(
    projectName,
    service,
    env,
    deadline,
    "healthy",
    composeFile,
  );
}

async function waitForRunning(projectName, service, env, deadline) {
  return pollWithDeadline({
    deadline,
    intervalMs: POLL_INTERVAL_MS,
    sleep,
    attempt: async () => {
      const id = await serviceContainerId(
        projectName,
        service,
        env,
        deadline.timeoutFor(DOCKER_TIMEOUT_MS),
      );
      if (
        id.length > 0 &&
        parseHealthStatus(
          await inspectContainer(id, deadline.timeoutFor(DOCKER_TIMEOUT_MS)),
        ).running
      ) {
        return { done: true, value: id };
      }
      return { done: false };
    },
    onTimeout: () =>
      new DeploymentContractError(
        `Service ${service} did not start within its deadline.`,
      ),
  });
}

async function waitForExit(
  projectName,
  service,
  env,
  deadline,
  composeFile = "compose.yaml",
) {
  return pollWithDeadline({
    deadline,
    intervalMs: POLL_INTERVAL_MS,
    sleep,
    attempt: async () => {
      const id = await serviceContainerId(
        projectName,
        service,
        env,
        deadline.timeoutFor(DOCKER_TIMEOUT_MS),
        composeFile,
      );
      if (
        id.length > 0 &&
        !parseHealthStatus(
          await inspectContainer(id, deadline.timeoutFor(DOCKER_TIMEOUT_MS)),
        ).running
      ) {
        return {
          done: true,
          value: {
            id,
            exitCode: await inspectExitCode(
              id,
              deadline.timeoutFor(DOCKER_TIMEOUT_MS),
            ),
          },
        };
      }
      return { done: false };
    },
    onTimeout: () =>
      new DeploymentContractError(
        `Service ${service} did not exit within its deadline.`,
      ),
  });
}

// Runs a compose action and its follow-up wait under ONE shared end-to-end
// deadline, so the action (e.g. `up`) cannot consume its own default 180s
// before the wait's budget even begins.
async function composeActionThenWait(
  projectName,
  args,
  env,
  budgetMs,
  wait,
  { allowFailure = false } = {},
) {
  const deadline = Deadline.after(budgetMs);
  await compose(projectName, args, {
    env,
    timeoutMs: deadline.timeoutFor(COMPOSE_TIMEOUT_MS),
    allowFailure,
  });
  return wait(deadline);
}

async function appBaseUrl(projectName, env, composeFile = "compose.yaml") {
  const result = await compose(projectName, ["port", "app", CONTAINER_PORT], {
    env,
    composeFile,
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
// the secret value never surfaces in an operator-visible artifact. It fails
// closed: a nonzero `compose logs` (or any inspect) is an error, never
// silently-omitted disclosure data that could hide a leaked canary.
async function collectStackDisclosure(
  projectName,
  env,
  containerIds,
  composeFile = "compose.yaml",
) {
  const logs = requireProcessSuccess(
    await compose(projectName, ["logs", "--no-color", "--no-log-prefix"], {
      env,
      allowFailure: true,
      composeFile,
    }),
    "compose",
  );
  let combined = `${logs.stdout}${logs.stderr}`;
  for (const id of containerIds) {
    if (id.length > 0) {
      combined += await inspectContainer(id);
    }
  }
  return combined;
}

async function collectContainerDisclosure(container) {
  const logs = requireProcessSuccess(
    await docker(["logs", container], { allowFailure: true }),
    "logs",
  );
  return `${logs.stdout}${logs.stderr}${await inspectContainer(container)}`;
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
      response: await probe(baseUrl, "/missing-page", { method: "POST" }),
    },
  ];

  return evaluateHttpSmoke(probes);
}

// Fresh install → ordered startup → HTTP surface → network isolation →
// restart re-readiness → named-volume persistence → idempotent re-migration.
async function freshInstallScenario(image) {
  return withTemporaryDirectory("legivum-stack-fresh-", async (directory) => {
    const registry = createSecretRegistry();
    const password = registry.mint("database-password");
    const secrets = await writeStackSecrets(directory, { canary: password });
    const env = stackEnvironment({ image, ...secrets });
    const projectName = uniqueProjectName();
    // Accumulates disclosure across every lifecycle phase so a canary that
    // surfaces only in a phase whose containers are later replaced is still
    // scanned at the end.
    const disclosures = [];
    return runStackScenario(projectName, env, async () => {
      const assertions = [];
      // The complete dependency chain has one end-to-end budget. The compose
      // action, database health, migration exit and app health cannot each
      // reset the clock and turn a 120s startup contract into several minutes.
      const { databaseId, migrate, appId } = await runWithinDeadline(
        READINESS_TIMEOUT_MS,
        async (deadline) => {
          await compose(projectName, ["up", "--detach"], {
            env,
            timeoutMs: deadline.timeoutFor(COMPOSE_TIMEOUT_MS),
          });
          const databaseId = await waitForHealthy(
            projectName,
            "database",
            env,
            deadline,
          );
          const migrate = await waitForExit(
            projectName,
            "migrate",
            env,
            deadline,
          );
          const appId = await waitForHealthy(projectName, "app", env, deadline);
          return { databaseId, migrate, appId };
        },
      );
      assertions.push({ name: "database-becomes-healthy", passed: true });
      assertions.push({
        name: "migrate-completes-successfully",
        passed: migrate.exitCode === 0,
      });
      assertions.push({ name: "app-reports-healthy", passed: true });

      assertions.push(
        ...(await probeStack(await appBaseUrl(projectName, env))),
      );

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

      // Phase 1 disclosure (install): captured now because the replacement
      // below swaps these containers and drops their logs.
      disclosures.push(await collectProjectDisclosure(projectName, env));

      // Bounded restart re-readiness: the restart action AND the wait for the
      // app to report healthy again share one end-to-end 30s budget.
      const restartDeadline = Deadline.after(RESTART_TIMEOUT_MS);
      await compose(projectName, ["restart", "app"], {
        env,
        timeoutMs: restartDeadline.timeoutFor(COMPOSE_TIMEOUT_MS),
      });
      await waitForHealthy(projectName, "app", env, restartDeadline);
      const restart = await probe(
        await appBaseUrl(projectName, env),
        "/health/ready",
      );
      assertions.push({
        name: "app-recovers-within-restart-budget",
        passed: restart.status === 200,
      });

      // Phase 2 disclosure (restart): the restarted app keeps its id but may
      // have logged anew.
      disclosures.push(await collectProjectDisclosure(projectName, env));

      // Replace every container while keeping the data volume, then migrate
      // again: this proves named-volume persistence and idempotent migration.
      await compose(
        projectName,
        ["down", "--remove-orphans", "--timeout", "10"],
        {
          env,
        },
      );
      const { secondMigrate } = await runWithinDeadline(
        READINESS_TIMEOUT_MS,
        async (deadline) => {
          await compose(projectName, ["up", "--detach"], {
            env,
            timeoutMs: deadline.timeoutFor(COMPOSE_TIMEOUT_MS),
          });
          await waitForHealthy(projectName, "database", env, deadline);
          const secondMigrate = await waitForExit(
            projectName,
            "migrate",
            env,
            deadline,
          );
          await waitForHealthy(projectName, "app", env, deadline);
          return { secondMigrate };
        },
      );
      assertions.push({
        name: "second-migration-completes-successfully",
        passed: secondMigrate.exitCode === 0,
      });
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

      // Phase 3 disclosure (replacement) plus the end-of-lifecycle scan of
      // every registered canary across all accumulated phases.
      disclosures.push(await collectProjectDisclosure(projectName, env));
      registry.assertNotDisclosed(disclosures.join("\n"), "fresh-install");
      assertions.push({
        name: "secret-canary-stays-out-of-logs-and-inspect",
        passed: true,
      });

      return assertions;
    });
  });
}

// Unmigrated database: liveness stays 200 while readiness is a detail-free 503.
async function unmigratedReadinessScenario(image) {
  return withTemporaryDirectory(
    "legivum-stack-unmigrated-",
    async (directory) => {
      const registry = createSecretRegistry();
      const password = registry.mint("database-password");
      const secrets = await writeStackSecrets(directory, { canary: password });
      const env = stackEnvironment({ image, ...secrets });
      const projectName = uniqueProjectName();
      return runStackScenario(projectName, env, async () => {
        const assertions = [];
        // Start the database and the app but never the migrator. Each `up`
        // shares one end-to-end budget with its follow-up wait.
        await composeActionThenWait(
          projectName,
          ["up", "--detach", "--no-deps", "database"],
          env,
          READINESS_TIMEOUT_MS,
          (deadline) => waitForHealthy(projectName, "database", env, deadline),
        );
        await composeActionThenWait(
          projectName,
          ["up", "--detach", "--no-deps", "app"],
          env,
          READINESS_TIMEOUT_MS,
          (deadline) => waitForRunning(projectName, "app", env, deadline),
        );

        // The app never reports healthy while unmigrated, so wait for its HTTP
        // port to accept connections (liveness) before probing readiness.
        const baseUrl = await appBaseUrl(projectName, env);
        const controller = new AbortController();
        await waitForLiveness(
          baseUrl,
          Deadline.after(READINESS_TIMEOUT_MS),
          controller.signal,
        );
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
            !ready.body.includes(password),
        });

        // The container healthcheck runs the same `--health-check` probe, so an
        // unmigrated app must drive Docker health to `unhealthy` within a
        // bounded deadline and stay there — proving the healthcheck is wired and
        // gates readiness, not merely present.
        const unhealthyId = await waitForHealthState(
          projectName,
          "app",
          env,
          Deadline.after(HEALTH_STATE_TIMEOUT_MS),
          "unhealthy",
        );
        const settled = parseHealthStatus(
          await inspectContainer(unhealthyId, DOCKER_TIMEOUT_MS),
        );
        assertions.push({
          name: "unmigrated-health-becomes-and-stays-unhealthy",
          passed: settled.status === "unhealthy" && settled.running,
        });

        // End-of-scenario scan of the unmigrated logs and inspect output.
        registry.assertNotDisclosed(
          await collectProjectDisclosure(projectName, env),
          "unmigrated",
        );
        assertions.push({
          name: "unmigrated-secret-canary-stays-out-of-logs-and-inspect",
          passed: true,
        });
        return assertions;
      });
    },
  );
}

// Failed migrator: the one-shot migration fails against a reachable database
// with the wrong credential, and the application must refuse to start.
async function failedMigratorScenario(image) {
  return withTemporaryDirectory("legivum-stack-failed-", async (directory) => {
    const registry = createSecretRegistry();
    const password = registry.mint("database-password");
    // The wrong client password is itself a random, registered canary — never a
    // literal — so it is scanned alongside the database password.
    const clientPassword = registry.mint("failed-migrator-client-password");
    const secrets = await writeStackSecrets(directory, {
      canary: password,
      connectionPassword: clientPassword,
    });
    const env = stackEnvironment({ image, ...secrets });
    const projectName = uniqueProjectName();
    return runStackScenario(projectName, env, async () => {
      const assertions = [];
      await composeActionThenWait(
        projectName,
        ["up", "--detach", "--no-deps", "database"],
        env,
        READINESS_TIMEOUT_MS,
        (deadline) => waitForHealthy(projectName, "database", env, deadline),
      );

      // The one-shot migrate `up` (allowed to fail) shares one end-to-end
      // budget with the wait for its exit.
      const migrate = await composeActionThenWait(
        projectName,
        ["up", "--detach", "migrate"],
        env,
        STAGE_TIMEOUT_MS,
        (deadline) => waitForExit(projectName, "migrate", env, deadline),
        { allowFailure: true },
      );
      assertions.push({
        name: "failed-migrator-exits-non-zero",
        passed: migrate.exitCode !== 0,
      });

      const { appStart, appRunning } = await runWithinDeadline(
        STAGE_TIMEOUT_MS,
        async (deadline) => {
          const appStart = await compose(
            projectName,
            ["up", "--detach", "app"],
            {
              env,
              allowFailure: true,
              timeoutMs: deadline.timeoutFor(COMPOSE_TIMEOUT_MS),
            },
          );
          const appId = await serviceContainerId(
            projectName,
            "app",
            env,
            deadline.timeoutFor(DOCKER_TIMEOUT_MS),
          );
          const appRunning =
            appId.length > 0 &&
            parseHealthStatus(
              await inspectContainer(
                appId,
                deadline.timeoutFor(DOCKER_TIMEOUT_MS),
              ),
            ).running;
          return { appStart, appRunning };
        },
      );
      assertions.push({
        name: "app-refuses-to-start-after-failed-migrator",
        passed: appStart.exitCode !== 0 && !appRunning,
      });

      // End-of-scenario scan of both the database password and the random
      // wrong client credential across the whole project (database + migrate +
      // app) logs and inspect output.
      registry.assertNotDisclosed(
        await collectProjectDisclosure(projectName, env),
        "failed-migrator",
      );
      assertions.push({
        name: "failed-scenario-keeps-secret-canary-hidden",
        passed: true,
      });
      return assertions;
    });
  });
}

// Counts the project-label-scoped containers, networks, and volumes still
// present after a teardown. The compose project name is the label value.
async function inspectProjectLeftovers(projectName) {
  const label = `label=com.docker.compose.project=${projectName}`;
  // Each listing must succeed: a failed command is a sanitized error, never an
  // inferred-zero (clean) result from empty stdout.
  const containers = countLeftoverLines(
    requireProcessSuccess(
      await docker(["ps", "-aq", "--filter", label], { allowFailure: true }),
      "ps",
    ).stdout,
  );
  const networks = countLeftoverLines(
    requireProcessSuccess(
      await docker(["network", "ls", "-q", "--filter", label], {
        allowFailure: true,
      }),
      "network",
    ).stdout,
  );
  const volumes = countLeftoverLines(
    requireProcessSuccess(
      await docker(["volume", "ls", "-q", "--filter", label], {
        allowFailure: true,
      }),
      "volume",
    ).stdout,
  );
  return { containers, networks, volumes };
}

// Always attempts the teardown, then verifies nothing survives. It never
// swallows failure: a non-zero `down` or any leftover container/network/volume
// raises a stable, sanitized error.
async function tearDownComposeProject(
  projectName,
  env,
  composeFile = "compose.yaml",
) {
  const down = await compose(
    projectName,
    ["down", "--volumes", "--remove-orphans", "--timeout", "10"],
    { env, allowFailure: true, composeFile },
  );
  const leftovers = await inspectProjectLeftovers(projectName);
  assertCleanTeardown(down.exitCode, leftovers);
}

// Runs a stack scenario and guarantees cleanup in a `finally`, preserving BOTH
// the scenario (primary) failure and any cleanup failure without leaking raw
// stderr or paths.
async function runStackScenario(projectName, env, action) {
  let primaryError = null;
  let cleanupError = null;
  let result;
  try {
    result = await action();
  } catch (error) {
    primaryError = error;
  } finally {
    try {
      await tearDownComposeProject(projectName, env);
    } catch (error) {
      cleanupError = error;
    }
  }
  if (primaryError && cleanupError) {
    throw combineFailures(primaryError, cleanupError);
  }
  if (primaryError) {
    throw primaryError;
  }
  if (cleanupError) {
    throw cleanupError;
  }
  return result;
}

// Resolves every project container id (project-wide, all services) and collects
// their logs and inspection so an end-of-scenario canary scan sees the live
// containers even after a replacement swapped their ids. The `compose ps` fails
// closed: a nonzero listing is an error, never an inferred-empty project.
async function collectProjectDisclosure(
  projectName,
  env,
  composeFile = "compose.yaml",
) {
  const ps = requireProcessSuccess(
    await compose(projectName, ["ps", "--all", "--quiet"], {
      env,
      allowFailure: true,
      composeFile,
    }),
    "compose",
  );
  const ids = ps.stdout
    .trim()
    .split(/\r?\n/)
    .map((id) => id.trim())
    .filter((id) => id.length > 0);
  return collectStackDisclosure(projectName, env, ids, composeFile);
}

async function inspectExternalDatabaseLeftovers(runLabel) {
  const containers = countLeftoverLines(
    requireProcessSuccess(
      await docker(
        [
          "ps",
          "-aq",
          "--filter",
          `label=${EXTERNAL_DATABASE_RUN_LABEL}=${runLabel}`,
        ],
        { allowFailure: true },
      ),
      "ps",
    ).stdout,
  );
  const volumes = countLeftoverLines(
    requireProcessSuccess(
      await docker(
        [
          "volume",
          "ls",
          "-q",
          "--filter",
          `label=${EXTERNAL_DATABASE_RUN_LABEL}=${runLabel}`,
        ],
        { allowFailure: true },
      ),
      "volume",
    ).stdout,
  );
  return { containers, volumes };
}

async function exactVolumeExists(volumeName) {
  const result = requireProcessSuccess(
    await docker(
      [
        "volume",
        "ls",
        "--format",
        "{{.Name}}",
        "--filter",
        `name=${volumeName}`,
      ],
      { allowFailure: true },
    ),
    "volume",
  );
  return result.stdout
    .split(/\r?\n/)
    .map((name) => name.trim())
    .some((name) => name === volumeName);
}

async function cleanExternalStack(projectName, env, databaseState) {
  let cleanupError = null;

  try {
    const ownedContainers = requireProcessSuccess(
      await docker(
        [
          "ps",
          "-aq",
          "--filter",
          `label=${EXTERNAL_DATABASE_RUN_LABEL}=${projectName}`,
          "--filter",
          `label=${EXTERNAL_DATABASE_OWNER_LABEL}=${databaseState.ownerToken}`,
        ],
        { allowFailure: true },
      ),
      "ps",
    ).stdout
      .split(/\r?\n/)
      .map((id) => id.trim())
      .filter((id) => id.length > 0);
    for (const container of ownedContainers) {
      requireProcessSuccess(
        await docker(["rm", "--force", container], {
          allowFailure: true,
        }),
        "rm",
      );
    }
  } catch (error) {
    cleanupError = error;
  }

  try {
    if (await exactVolumeExists(databaseState.volumeName)) {
      const ownership = parseExternalDatabaseVolumeOwnership(
        (
          await docker(["volume", "inspect", databaseState.volumeName])
        ).stdout,
        {
          volumeName: databaseState.volumeName,
          runLabel: projectName,
          ownerToken: databaseState.ownerToken,
        },
      );
      if (!ownership) {
        throw new DeploymentContractError(
          "External database volume ownership could not be proven.",
        );
      }
      requireProcessSuccess(
        await docker(["volume", "rm", databaseState.volumeName], {
          allowFailure: true,
        }),
        "volume",
      );
    }
  } catch (error) {
    cleanupError =
      cleanupError === null ? error : combineFailures(cleanupError, error);
  }

  try {
    await tearDownComposeProject(projectName, env, EXTERNAL_COMPOSE_FILE);
  } catch (error) {
    cleanupError =
      cleanupError === null ? error : combineFailures(cleanupError, error);
  }

  try {
    const leftovers = await inspectExternalDatabaseLeftovers(projectName);
    assertNoExternalDatabaseLeftovers(leftovers);
  } catch (error) {
    cleanupError =
      cleanupError === null ? error : combineFailures(cleanupError, error);
  }

  if (cleanupError !== null) {
    throw cleanupError;
  }
}

async function runExternalStackScenario(
  projectName,
  env,
  { volumeName, ownerToken },
  action,
) {
  const databaseState = { container: null, volumeName, ownerToken };
  let primaryError = null;
  let cleanupError = null;
  let result;
  try {
    result = await action(databaseState);
  } catch (error) {
    primaryError = error;
  } finally {
    try {
      await cleanExternalStack(projectName, env, databaseState);
    } catch (error) {
      cleanupError = error;
    }
  }
  if (primaryError && cleanupError) {
    throw combineFailures(primaryError, cleanupError);
  }
  if (primaryError) {
    throw primaryError;
  }
  if (cleanupError) {
    throw cleanupError;
  }
  return [
    ...result,
    { name: "external-resources-are-fully-cleaned", passed: true },
  ];
}

// Provisions PostgreSQL outside the external Compose topology, attaches it to
// the scenario's isolated network, and exercises the supported operator path
// end to end without publishing the database to the host.
async function externalDatabaseScenario(image) {
  return withTemporaryDirectory(
    "legivum-stack-external-",
    async (directory) => {
      const registry = createSecretRegistry();
      const password = registry.mint("external-database-password");
      const secrets = await writeStackSecrets(directory, {
        canary: password,
        databaseHost: "external-database",
      });
      const env = externalStackEnvironment({ image, ...secrets });
      const projectName = uniqueProjectName();
      const databaseName = `${projectName}-external-database`;
      const dataVolumeName = `${projectName}-external-database-data`;
      const networkName = `${projectName}_default`;
      const ownerToken = `owner-${randomBytes(16).toString("hex")}`;

      return runExternalStackScenario(
        projectName,
        env,
        { volumeName: dataVolumeName, ownerToken },
        async (databaseState) => {
          const assertions = [];
          const setupDeadline = Deadline.after(READINESS_TIMEOUT_MS);

          // `create` prepares only the external app/migrator containers and
          // their isolated network; neither service starts before the
          // independently managed database is attached and healthy.
          await compose(projectName, ["create"], {
            env,
            composeFile: EXTERNAL_COMPOSE_FILE,
            timeoutMs: setupDeadline.timeoutFor(COMPOSE_TIMEOUT_MS),
          });
          if (await exactVolumeExists(dataVolumeName)) {
            throw new DeploymentContractError(
              "External database volume name collides with an existing resource.",
            );
          }
          await docker(
            createExternalDatabaseVolumeArguments({
              volumeName: dataVolumeName,
              runLabel: projectName,
              ownerToken,
            }),
            { timeoutMs: setupDeadline.timeoutFor(DOCKER_TIMEOUT_MS) },
          );
          if (!(await exactVolumeExists(dataVolumeName))) {
            throw new DeploymentContractError(
              "External database volume creation was not observable.",
            );
          }
          const volumeIsOwned = parseExternalDatabaseVolumeOwnership(
            (
              await docker(["volume", "inspect", dataVolumeName], {
                timeoutMs: setupDeadline.timeoutFor(DOCKER_TIMEOUT_MS),
              })
            ).stdout,
            { volumeName: dataVolumeName, runLabel: projectName, ownerToken },
          );
          if (!volumeIsOwned) {
            throw new DeploymentContractError(
              "External database volume ownership could not be proven.",
            );
          }
          const database = await docker(
            createExternalDatabaseContainerArguments({
              containerName: databaseName,
              dataVolumeName,
              networkName,
              ownerToken,
              passwordFilePath: secrets.passwordSecretPath,
              runLabel: projectName,
            }),
            { timeoutMs: setupDeadline.timeoutFor(DOCKER_TIMEOUT_MS) },
          );
          databaseState.container = database.stdout.trim();
          if (databaseState.container.length === 0) {
            throw new DeploymentContractError(
              "External database provisioning returned no container.",
            );
          }
          await waitForContainerHealthy(databaseState.container, setupDeadline);
          assertions.push({
            name: "external-database-becomes-healthy",
            passed: true,
          });

          const { migrate, appId } = await runWithinDeadline(
            READINESS_TIMEOUT_MS,
            async (deadline) => {
              await compose(projectName, ["up", "--detach"], {
                env,
                composeFile: EXTERNAL_COMPOSE_FILE,
                timeoutMs: deadline.timeoutFor(COMPOSE_TIMEOUT_MS),
              });
              const migrate = await waitForExit(
                projectName,
                "migrate",
                env,
                deadline,
                EXTERNAL_COMPOSE_FILE,
              );
              const appId = await waitForHealthy(
                projectName,
                "app",
                env,
                deadline,
                EXTERNAL_COMPOSE_FILE,
              );
              return { migrate, appId };
            },
          );
          assertions.push({
            name: "external-migrate-completes-successfully",
            passed: migrate.exitCode === 0,
          });
          assertions.push({
            name: "external-migration-precedes-app-start",
            passed: migrationPrecedesApplication(
              await inspectContainer(migrate.id),
              await inspectContainer(appId),
            ),
          });

          const baseUrl = await appBaseUrl(
            projectName,
            env,
            EXTERNAL_COMPOSE_FILE,
          );
          const live = await probe(baseUrl, "/health/live");
          const ready = await probe(baseUrl, "/health/ready");
          assertions.push({
            name: "external-liveness-is-200",
            passed: live.status === 200,
          });
          assertions.push({
            name: "external-readiness-is-200",
            passed: ready.status === 200,
          });

          const appBindings = parseHostPortBindings(
            await inspectContainer(appId),
          );
          assertions.push({
            name: "external-app-runtime-binding-is-loopback-only",
            passed:
              appBindings.length > 0 &&
              appBindings.every((binding) => binding.hostIp === "127.0.0.1"),
          });
          assertions.push({
            name: "external-database-has-no-host-port",
            passed:
              parseHostPortBindings(
                await inspectContainer(databaseState.container),
              ).length === 0,
          });

          const restartDeadline = Deadline.after(RESTART_TIMEOUT_MS);
          await compose(projectName, ["restart", "app"], {
            env,
            composeFile: EXTERNAL_COMPOSE_FILE,
            timeoutMs: restartDeadline.timeoutFor(COMPOSE_TIMEOUT_MS),
          });
          await waitForHealthy(
            projectName,
            "app",
            env,
            restartDeadline,
            EXTERNAL_COMPOSE_FILE,
          );
          const restartReady = await probe(
            await appBaseUrl(projectName, env, EXTERNAL_COMPOSE_FILE),
            "/health/ready",
          );
          const migrateAfterRestart = await serviceContainerId(
            projectName,
            "migrate",
            env,
            DOCKER_TIMEOUT_MS,
            EXTERNAL_COMPOSE_FILE,
          );
          assertions.push({
            name: "external-app-recovers-after-restart",
            passed: restartReady.status === 200,
          });
          assertions.push({
            name: "external-restart-does-not-rerun-migration",
            passed:
              migrateAfterRestart === migrate.id &&
              (await inspectExitCode(migrateAfterRestart)) === 0,
          });

          const disclosure = `${await collectProjectDisclosure(
            projectName,
            env,
            EXTERNAL_COMPOSE_FILE,
          )}${await collectContainerDisclosure(databaseState.container)}`;
          registry.assertNotDisclosed(disclosure, "external-database");
          assertions.push({
            name: "external-secret-canary-stays-out-of-logs-and-inspect",
            passed: true,
          });
          return assertions;
        },
      );
    },
  );
}

// ---------------------------------------------------------------------------
// First-administrator lifecycle smoke.
//
// Proves the real product slice end to end against the running bundled stack:
// admin `setup-link` → /setup shell → POST /api/v1/setup/complete →
// GET /auth/me → restart + container replacement (retaining the database and
// data-protection volumes) → POST /auth/logout → POST /api/v1/auth/login. Every
// secret it touches (database password, admin password, generated setup
// credential, session cookie value, CSRF token) is a registered canary scanned
// across all accumulated logs/inspect/config. The admin stdout is captured only
// in bounded process memory and is deliberately never added to that scan.
// ---------------------------------------------------------------------------

// One strict JSON/HTTP call against the running app. It bounds the timeout and
// body, checks the exact status (and content type when given), and never logs a
// header, cookie, or body. The failure message carries only the non-secret path
// and the observed/expected status.
async function callApi(
  baseUrl,
  requestPath,
  {
    method = "GET",
    cookies = null,
    csrfToken = undefined,
    json = undefined,
    expectedStatus,
    expectContentType = null,
  },
) {
  const headers = { accept: "application/json" };
  if (cookies !== null) {
    headers.cookie = formatCookieHeader(cookies);
  }
  if (csrfToken !== undefined) {
    headers[CSRF_HEADER_NAME] = csrfToken;
  }
  let body;
  if (json !== undefined) {
    headers["content-type"] = "application/json";
    body = JSON.stringify(json);
  }
  const result = await sendHttp({
    url: new URL(requestPath, baseUrl),
    method,
    headers,
    body,
    timeoutMs: PROBE_TIMEOUT_MS,
  });
  if (result.status !== expectedStatus) {
    throw new DeploymentContractError(
      `Lifecycle ${requestPath} returned status ${result.status}, expected ${expectedStatus}.`,
    );
  }
  if (
    expectContentType !== null &&
    !result.contentType.startsWith(expectContentType)
  ) {
    throw new DeploymentContractError(
      `Lifecycle ${requestPath} returned an unexpected content type.`,
    );
  }
  return result;
}

// Reads the session cookie, antiforgery cookie, and CSRF request token from an
// authenticated response body + Set-Cookie set. Registers the session cookie
// value and CSRF token as canaries under a phase-scoped label so a later scan
// covers them. Never logs any of the three.
function captureAuthMaterial(registry, phase, result) {
  const account = decodeJsonBody(result.text);
  const cookies = parseSetCookies(result.setCookies);
  const session = selectCookie(cookies, SESSION_COOKIE_NAME);
  const antiforgery = selectCookie(cookies, ANTIFORGERY_COOKIE_NAME);
  if (typeof account.csrfToken !== "string" || account.csrfToken.length === 0) {
    throw new DeploymentContractError(
      "The authenticated response did not carry a CSRF token.",
    );
  }
  registry.register(`${phase}-session-cookie`, session);
  registry.register(`${phase}-csrf-token`, account.csrfToken);
  registry.register(`${phase}-antiforgery-cookie`, antiforgery);
  return {
    account,
    session,
    antiforgery,
    csrfToken: account.csrfToken,
  };
}

// A stable, non-secret fingerprint of a named volume: its name plus creation
// timestamp. If the volume is not recreated across container replacement the
// fingerprint is identical. It never reads volume contents.
async function volumeFingerprint(volumeName) {
  const result = await docker([
    "volume",
    "inspect",
    "--format",
    "{{.Name}}|{{.CreatedAt}}",
    volumeName,
  ]);
  return result.stdout.trim();
}

// Counts the key-ring files on the data-protection volume without reading any
// key material: a throwaway, network-isolated, read-only container lists the
// directory and only the resulting count (never a filename) reaches stdout.
async function countDataProtectionKeys(image, volumeName) {
  const result = await docker([
    "run",
    "--rm",
    "--network",
    "none",
    "--read-only",
    "--entrypoint",
    "sh",
    "--volume",
    `${volumeName}:/keys:ro`,
    image,
    "-c",
    "ls -1 /keys | wc -l",
  ]);
  const count = Number.parseInt(result.stdout.trim(), 10);
  if (!Number.isSafeInteger(count) || count < 0) {
    throw new DeploymentContractError(
      "The data-protection key count could not be read.",
    );
  }
  return count;
}

async function firstAdminLifecycleScenario(image) {
  return withTemporaryDirectory(
    "legivum-stack-lifecycle-",
    async (directory) => {
      const registry = createSecretRegistry();
      // The database password and the first-admin account password are both
      // registry-minted canaries, never literals.
      const databasePassword = registry.mint("lifecycle-database-password");
      const accountPassword = registry.mint("lifecycle-account-password");
      const secrets = await writeStackSecrets(directory, {
        canary: databasePassword,
      });
      const env = stackEnvironment({ image, ...secrets });
      const projectName = uniqueProjectName();
      const volumeName = `${projectName}_${DATA_PROTECTION_VOLUME_SUFFIX}`;
      const disclosures = [];

      return runStackScenario(projectName, env, async () => {
        const assertions = [];

        // Bring the bundled stack up: database healthy → migrate exit 0 → app
        // healthy, all under one end-to-end budget.
        const { migrate } = await runWithinDeadline(
          READINESS_TIMEOUT_MS,
          async (deadline) => {
            await compose(projectName, ["up", "--detach"], {
              env,
              timeoutMs: deadline.timeoutFor(COMPOSE_TIMEOUT_MS),
            });
            await waitForHealthy(projectName, "database", env, deadline);
            const migrate = await waitForExit(
              projectName,
              "migrate",
              env,
              deadline,
            );
            await waitForHealthy(projectName, "app", env, deadline);
            return { migrate };
          },
        );
        assertions.push({
          name: "lifecycle-migrate-completes-successfully",
          passed: migrate.exitCode === 0,
        });

        const baseUrl = await appBaseUrl(projectName, env);

        // Mint the setup link through the real opt-in admin one-shot with a
        // LEGIVUM_ORIGIN that matches the mapped loopback port. The stdout is
        // captured only in bounded process memory and is NEVER added to the
        // disclosure scan.
        const adminEnv = { ...env, LEGIVUM_ORIGIN: baseUrl };
        const adminRun = await compose(
          projectName,
          ["run", "--rm", "admin", "setup-link"],
          { env: adminEnv, timeoutMs: STAGE_TIMEOUT_MS },
        );
        const setupLink = parseSetupLink(adminRun.stdout, { origin: baseUrl });
        // The generated credential/token is a live secret: register it as a
        // canary before it is ever used.
        registry.register("setup-credential", setupLink.credential);
        assertions.push({
          name: "lifecycle-setup-link-origin-and-shape-are-safe",
          passed:
            setupLink.setupUrl === `${baseUrl}/setup` &&
            setupLink.fragment.startsWith("token="),
        });

        // The /setup URL path serves the real production shell. The credential
        // lives only in the fragment, which an HTTP request never transmits, so
        // requesting the bare path proves the shell is served without the token
        // reaching the server.
        const setupShell = await probe(baseUrl, "/setup");
        assertions.push({
          name: "lifecycle-setup-path-serves-production-shell",
          passed:
            setupShell.status === 200 &&
            setupShell.contentType.startsWith("text/html") &&
            setupShell.body.includes(SHELL_MARKER),
        });

        // Complete the first administrator through the real Host/DB.
        const completed = await callApi(baseUrl, "/api/v1/setup/complete", {
          method: "POST",
          json: {
            credential: setupLink.credential,
            username: LIFECYCLE_USERNAME,
            password: accountPassword,
          },
          expectedStatus: 200,
          expectContentType: "application/json",
        });
        const setup = captureAuthMaterial(registry, "setup", completed);
        assertions.push({
          name: "lifecycle-setup-complete-creates-instance-admin",
          passed:
            setup.account.username === LIFECYCLE_USERNAME &&
            setup.account.isInstanceAdmin === true &&
            typeof setup.account.accountId === "string" &&
            setup.account.accountId.length > 0,
        });

        const sessionCookies = [[SESSION_COOKIE_NAME, setup.session]];

        // The real session cookie authenticates before any restart.
        const meBefore = await callApi(baseUrl, "/api/v1/auth/me", {
          cookies: sessionCookies,
          expectedStatus: 200,
          expectContentType: "application/json",
        });
        assertions.push({
          name: "lifecycle-authenticated-projection-before-restart",
          passed:
            decodeJsonBody(meBefore.text).username === LIFECYCLE_USERNAME,
        });

        // Key-ring fingerprint before restart/replacement: at least one key
        // exists (setup-complete issued antiforgery material) and the named
        // volume identity is captured.
        const keyCountBefore = await countDataProtectionKeys(image, volumeName);
        const fingerprintBefore = await volumeFingerprint(volumeName);
        assertions.push({
          name: "lifecycle-key-ring-has-persisted-keys",
          passed: keyCountBefore >= 1,
        });

        const appIdBefore = await serviceContainerId(
          projectName,
          "app",
          env,
          DOCKER_TIMEOUT_MS,
        );
        disclosures.push(await collectProjectDisclosure(projectName, env));

        // Restart the application, then fully replace its container while
        // retaining both the database and data-protection named volumes.
        const restartDeadline = Deadline.after(RESTART_TIMEOUT_MS);
        await compose(projectName, ["restart", "app"], {
          env,
          timeoutMs: restartDeadline.timeoutFor(COMPOSE_TIMEOUT_MS),
        });
        await waitForHealthy(projectName, "app", env, restartDeadline);

        await runWithinDeadline(READINESS_TIMEOUT_MS, async (deadline) => {
          await compose(
            projectName,
            ["up", "--detach", "--force-recreate", "--no-deps", "app"],
            { env, timeoutMs: deadline.timeoutFor(COMPOSE_TIMEOUT_MS) },
          );
          await waitForHealthy(projectName, "app", env, deadline);
        });
        const appIdAfter = await serviceContainerId(
          projectName,
          "app",
          env,
          DOCKER_TIMEOUT_MS,
        );
        assertions.push({
          name: "lifecycle-app-container-is-replaced",
          passed:
            appIdBefore.length > 0 &&
            appIdAfter.length > 0 &&
            appIdBefore !== appIdAfter,
        });

        // Key-ring continuity: the named volume was not recreated and no key was
        // lost across the replacement.
        const keyCountAfter = await countDataProtectionKeys(image, volumeName);
        const fingerprintAfter = await volumeFingerprint(volumeName);
        assertions.push({
          name: "lifecycle-key-ring-volume-survives-replacement",
          passed:
            fingerprintAfter === fingerprintBefore &&
            keyCountAfter >= keyCountBefore &&
            keyCountAfter >= 1,
        });

        // The app URL may map to a new loopback port after replacement.
        const replacedBaseUrl = await appBaseUrl(projectName, env);

        // The original session still authenticates against the replaced app.
        const meAfter = await callApi(replacedBaseUrl, "/api/v1/auth/me", {
          cookies: sessionCookies,
          expectedStatus: 200,
          expectContentType: "application/json",
        });
        assertions.push({
          name: "lifecycle-original-session-authenticates-after-replacement",
          passed: decodeJsonBody(meAfter.text).username === LIFECYCLE_USERNAME,
        });
        disclosures.push(await collectProjectDisclosure(projectName, env));

        // Logout with the PRE-restart antiforgery cookie + CSRF token. Its
        // acceptance proves the Data-Protection key ring persisted across the
        // container replacement (the antiforgery material was protected with the
        // original keys).
        await callApi(replacedBaseUrl, "/api/v1/auth/logout", {
          method: "POST",
          cookies: [
            [SESSION_COOKIE_NAME, setup.session],
            [ANTIFORGERY_COOKIE_NAME, setup.antiforgery],
          ],
          csrfToken: setup.csrfToken,
          expectedStatus: 204,
        });
        assertions.push({
          name: "lifecycle-logout-accepts-pre-restart-antiforgery-material",
          passed: true,
        });

        // After logout the session is revoked.
        await callApi(replacedBaseUrl, "/api/v1/auth/me", {
          cookies: sessionCookies,
          expectedStatus: 401,
        });
        assertions.push({
          name: "lifecycle-session-is-unauthorized-after-logout",
          passed: true,
        });

        // Log in again with the real username/password: a fresh session and CSRF
        // token, then an authenticated projection.
        const loggedIn = await callApi(replacedBaseUrl, "/api/v1/auth/login", {
          method: "POST",
          json: {
            username: LIFECYCLE_USERNAME,
            password: accountPassword,
          },
          expectedStatus: 200,
          expectContentType: "application/json",
        });
        const login = captureAuthMaterial(registry, "login", loggedIn);
        assertions.push({
          name: "lifecycle-login-issues-fresh-session-and-csrf",
          passed:
            login.account.username === LIFECYCLE_USERNAME &&
            login.account.isInstanceAdmin === true &&
            login.session !== setup.session &&
            login.csrfToken !== setup.csrfToken,
        });

        const meLoggedIn = await callApi(replacedBaseUrl, "/api/v1/auth/me", {
          cookies: [[SESSION_COOKIE_NAME, login.session]],
          expectedStatus: 200,
          expectContentType: "application/json",
        });
        assertions.push({
          name: "lifecycle-authenticated-projection-after-login",
          passed:
            decodeJsonBody(meLoggedIn.text).username === LIFECYCLE_USERNAME,
        });

        // Final disclosure phase plus the compose config render, then the
        // end-of-lifecycle scan of every registered canary. The admin stdout is
        // intentionally absent from this bundle.
        disclosures.push(await collectProjectDisclosure(projectName, env));
        disclosures.push(
          await renderComposeConfig({
            projectName,
            connectionSecretPath: secrets.connectionSecretPath,
            passwordSecretPath: secrets.passwordSecretPath,
            image,
            format: "json",
            extraEnv: { LEGIVUM_ORIGIN: baseUrl },
            profiles: ["admin"],
          }),
        );
        const { scanned } = registry.assertNotDisclosed(
          disclosures.join("\n"),
          "first-admin-lifecycle",
        );
        assertions.push({
          name: "lifecycle-every-canary-stays-out-of-logs-inspect-and-config",
          passed: scanned === registry.size && scanned >= 8,
        });

        return assertions;
      });
    },
  );
}

async function run() {
  await assertRequiredRepositoryPaths(repositoryRoot, [
    "Dockerfile",
    ".dockerignore",
    "compose.yaml",
    "compose.runtime.yaml",
    "compose.external-db.yaml",
  ]);

  const tag = `legivum-smoke:${randomBytes(6).toString("hex")}`;
  await buildRuntimeImage(tag);
  try {
    const inspection = await inspectImage(tag);
    const user = assertRunsAsNonRoot(inspection.user);
    assertHostIsDefaultEntrypoint(inspection);
    assertImageLicenseLabel(
      inspection.labels["org.opencontainers.image.licenses"],
    );
    const runtimeFiles = await listImageFiles(tag);
    assertNoBuildTooling(runtimeFiles);
    assertLicenseBundle(runtimeFiles);
    assertManagementArtifact(runtimeFiles);
    assertDataProtectionKeyDirectory(runtimeFiles);
    const keyDirectoryOwner = await measureKeyDirectoryOwner(tag);
    const footprint = evaluateImageSize(await measureImageFootprint(tag));

    const inspectionAssertions = [
      { name: "runtime-user-is-non-root", passed: user.length > 0 },
      {
        name: "image-reports-architecture",
        passed: inspection.architecture.length > 0,
      },
      { name: "image-carries-license-bundle", passed: true },
      { name: "image-license-label-matches-repository", passed: true },
      { name: "image-ships-management-artifact", passed: true },
      { name: "image-pre-creates-key-directory", passed: true },
      {
        name: "key-directory-owned-by-runtime-user",
        passed: keyDirectoryOwner === RUNTIME_OWNER_UID,
      },
      {
        name: "image-size-stays-within-budget",
        passed: footprint.accepted,
      },
    ];
    const composeAssertions = await validateComposeConfig(tag);
    const smokeAssertions = await smokeContainer(tag);
    const freshInstallAssertions = await freshInstallScenario(tag);
    const unmigratedAssertions = await unmigratedReadinessScenario(tag);
    const failedMigratorAssertions = await failedMigratorScenario(tag);
    const externalDatabaseAssertions = await externalDatabaseScenario(tag);
    const firstAdminLifecycleAssertions =
      await firstAdminLifecycleScenario(tag);

    completeScenarioRun([
      ...inspectionAssertions,
      ...composeAssertions,
      ...smokeAssertions,
      ...freshInstallAssertions,
      ...unmigratedAssertions,
      ...failedMigratorAssertions,
      ...externalDatabaseAssertions,
      ...firstAdminLifecycleAssertions,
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
