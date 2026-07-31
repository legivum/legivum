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

const scriptDirectory = path.dirname(fileURLToPath(import.meta.url));
const repositoryRoot = path.resolve(scriptDirectory, "../..");

const BUILD_TIMEOUT_MS = 15 * 60 * 1000;
const DOCKER_TIMEOUT_MS = 60 * 1000;
const READINESS_TIMEOUT_MS = 120 * 1000;
const READINESS_INTERVAL_MS = 1000;
const CONTAINER_PORT = "8080";
const SHELL_MARKER = '<div id="root">';

async function docker(args, { timeoutMs = DOCKER_TIMEOUT_MS, env } = {}) {
  const result = await runBoundedProcess("docker", args, {
    cwd: repositoryRoot,
    timeoutMs,
    ...(env === undefined ? {} : { env }),
  });
  if (result.exitCode !== 0) {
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

    completeScenarioRun([
      ...inspectionAssertions,
      ...composeAssertions,
      ...smokeAssertions,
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
