import path from "node:path";

import {
  DeploymentContractError,
  requireProcessSuccess,
} from "./contract.mjs";

const POSTGRES_IMAGE = "postgres:18.4-alpine";
const SAFE_DOCKER_RESOURCE = /^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,127}$/;
const DOCKER_TIMESTAMP =
  /^(\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2})(?:\.(\d{1,9}))?Z$/;
const EXTERNAL_DATABASE_RUN_LABEL =
  "com.legivum.smoke.external-database";
const EXTERNAL_DATABASE_OWNER_LABEL = "com.legivum.smoke.owner";

export function createExternalDatabaseContainerArguments({
  containerName,
  dataVolumeName,
  networkName,
  ownerToken,
  passwordFilePath,
  runLabel,
}) {
  if (
    !SAFE_DOCKER_RESOURCE.test(containerName ?? "") ||
    !SAFE_DOCKER_RESOURCE.test(dataVolumeName ?? "") ||
    !SAFE_DOCKER_RESOURCE.test(networkName ?? "") ||
    !SAFE_DOCKER_RESOURCE.test(ownerToken ?? "") ||
    !SAFE_DOCKER_RESOURCE.test(runLabel ?? "") ||
    typeof passwordFilePath !== "string" ||
    !path.isAbsolute(passwordFilePath) ||
    /[,\0\r\n]/.test(passwordFilePath)
  ) {
    throw new DeploymentContractError(
      "External database provisioning inputs are invalid.",
    );
  }

  return [
    "run",
    "--detach",
    "--name",
    containerName,
    "--label",
    `${EXTERNAL_DATABASE_RUN_LABEL}=${runLabel}`,
    "--label",
    `${EXTERNAL_DATABASE_OWNER_LABEL}=${ownerToken}`,
    "--network",
    networkName,
    "--network-alias",
    "external-database",
    "--env",
    "POSTGRES_DB=legivum",
    "--env",
    "POSTGRES_USER=legivum",
    "--env",
    "POSTGRES_PASSWORD_FILE=/run/secrets/postgres_password",
    "--mount",
    `type=bind,source=${passwordFilePath},target=/run/secrets/postgres_password,readonly`,
    "--mount",
    `type=volume,source=${dataVolumeName},target=/var/lib/postgresql,volume-nocopy`,
    "--health-cmd",
    "pg_isready -U legivum -d legivum",
    "--health-interval",
    "1s",
    "--health-timeout",
    "5s",
    "--health-retries",
    "30",
    "--health-start-period",
    "5s",
    POSTGRES_IMAGE,
  ];
}

export function createExternalDatabaseVolumeArguments({
  volumeName,
  runLabel,
  ownerToken,
}) {
  if (
    !SAFE_DOCKER_RESOURCE.test(volumeName ?? "") ||
    !SAFE_DOCKER_RESOURCE.test(runLabel ?? "") ||
    !SAFE_DOCKER_RESOURCE.test(ownerToken ?? "")
  ) {
    throw new DeploymentContractError(
      "External database volume inputs are invalid.",
    );
  }
  return [
    "volume",
    "create",
    "--label",
    `${EXTERNAL_DATABASE_RUN_LABEL}=${runLabel}`,
    "--label",
    `${EXTERNAL_DATABASE_OWNER_LABEL}=${ownerToken}`,
    volumeName,
  ];
}

export function assertNoExternalDatabaseLeftovers(leftovers) {
  if (
    leftovers === null ||
    typeof leftovers !== "object" ||
    !Number.isInteger(leftovers.containers) ||
    leftovers.containers < 0 ||
    !Number.isInteger(leftovers.volumes) ||
    leftovers.volumes < 0
  ) {
    throw new DeploymentContractError(
      "External database cleanup evidence is invalid.",
    );
  }
  if (leftovers.containers !== 0 || leftovers.volumes !== 0) {
    throw new DeploymentContractError(
      "External database cleanup left owned resources behind.",
    );
  }
  return true;
}

// Pure parsers for the real Compose stack smoke. Each turns a single Docker CLI
// output into a small, asserted value so the orchestration in
// `deployment-smoke.mjs` stays free of ad-hoc string handling.

function parseSingleInspection(raw) {
  if (typeof raw !== "string") {
    throw new DeploymentContractError(
      "A container inspection string is required.",
    );
  }
  let parsed;
  try {
    parsed = JSON.parse(raw);
  } catch {
    throw new DeploymentContractError(
      "Container inspection output is not JSON.",
    );
  }
  if (!Array.isArray(parsed) || parsed.length !== 1) {
    throw new DeploymentContractError(
      "Container inspection must describe exactly one container.",
    );
  }
  return parsed[0];
}

export function parseExternalDatabaseVolumeOwnership(
  raw,
  { volumeName, runLabel, ownerToken },
) {
  if (
    !SAFE_DOCKER_RESOURCE.test(volumeName ?? "") ||
    !SAFE_DOCKER_RESOURCE.test(runLabel ?? "") ||
    !SAFE_DOCKER_RESOURCE.test(ownerToken ?? "")
  ) {
    throw new DeploymentContractError(
      "External database volume inputs are invalid.",
    );
  }
  const volume = parseSingleInspection(raw);
  const labels = volume?.Labels ?? {};
  return (
    volume?.Name === volumeName &&
    labels[EXTERNAL_DATABASE_RUN_LABEL] === runLabel &&
    labels[EXTERNAL_DATABASE_OWNER_LABEL] === ownerToken
  );
}

export function parseHealthStatus(raw) {
  const state = parseSingleInspection(raw)?.State ?? {};
  const health = state.Health;
  const hasHealthcheck =
    health !== null && typeof health === "object" &&
    typeof health.Status === "string";
  return {
    hasHealthcheck,
    status: hasHealthcheck ? health.Status : null,
    running: state.Status === "running",
  };
}

export function migrationPrecedesApplication(migrationRaw, applicationRaw) {
  const migration = parseSingleInspection(migrationRaw)?.State ?? {};
  const application = parseSingleInspection(applicationRaw)?.State ?? {};
  const migrationFinishedAt = dockerTimestampNanoseconds(
    migration.FinishedAt,
  );
  const applicationStartedAt = dockerTimestampNanoseconds(
    application.StartedAt,
  );
  return (
    migration.Status === "exited" &&
    migration.ExitCode === 0 &&
    application.Status === "running" &&
    migrationFinishedAt !== null &&
    applicationStartedAt !== null &&
    migrationFinishedAt <= applicationStartedAt
  );
}

function dockerTimestampNanoseconds(value) {
  if (typeof value !== "string") {
    return null;
  }
  const match = DOCKER_TIMESTAMP.exec(value);
  if (match === null) {
    return null;
  }
  const epochMilliseconds = Date.parse(`${match[1]}Z`);
  if (!Number.isFinite(epochMilliseconds)) {
    return null;
  }
  const fraction = (match[2] ?? "").padEnd(9, "0");
  return (
    BigInt(epochMilliseconds) * 1_000_000n +
    BigInt(fraction.length === 0 ? "0" : fraction)
  );
}

export function parseHostPortBindings(raw) {
  const ports = parseSingleInspection(raw)?.NetworkSettings?.Ports ?? {};
  const bindings = [];
  for (const value of Object.values(ports)) {
    if (!Array.isArray(value)) {
      continue;
    }
    for (const binding of value) {
      if (binding !== null && typeof binding === "object") {
        bindings.push({
          hostIp: String(binding.HostIp ?? ""),
          hostPort: String(binding.HostPort ?? ""),
        });
      }
    }
  }
  return bindings;
}

export function parseMigrationHistoryCount(raw) {
  if (typeof raw !== "string" || raw.trim().length === 0) {
    throw new DeploymentContractError(
      "A migration history count row is required.",
    );
  }
  const trimmed = raw.trim();
  if (!/^\d+$/.test(trimmed)) {
    throw new DeploymentContractError(
      "The migration history count is not a plain integer.",
    );
  }
  return Number.parseInt(trimmed, 10);
}

export function parseServiceContainerId(result) {
  const output = requireProcessSuccess(result, "compose").stdout;
  return (
    output
      .trim()
      .split(/\r?\n/)
      .filter(Boolean)
      .at(-1) ?? ""
  );
}
