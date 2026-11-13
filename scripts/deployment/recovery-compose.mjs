import { DeploymentContractError } from "./contract.mjs";

export const RECOVERY_IMAGE =
  "postgres:18.4-alpine@sha256:9a8afca54e7861fd90fab5fdf4c42477a6b1cb7d293595148e674e0a3181de15";

const BACKUP_SERVICE = "backup";
const DATABASE_SERVICE = "database";
const RESTORE_DATABASE_SERVICE = "restore-database";
const RESTORE_CHECK_SERVICE = "restore-check";
const RECOVERY_PROFILE = "recovery";
const PASSWORD_SECRET = "recovery_database_password";
const PASSWORD_TARGET = "/run/secrets/recovery_database_password";
const BACKUP_TARGET = "/backups";
const SCRIPT_TARGET = "/opt/legivum/recovery";
const MEDIA_TARGET = "/media";
const BACKUP_ENTRYPOINT = Object.freeze([`${SCRIPT_TARGET}/backup.sh`]);
const REQUIRED_ENVIRONMENT = Object.freeze({
  LEGIVUM_BACKUP_ROOT: BACKUP_TARGET,
  LEGIVUM_MEDIA_ROOT: `${MEDIA_TARGET}/covers`,
  LEGIVUM_POSTGRES_PASSWORD_FILE: PASSWORD_TARGET,
});

export function evaluateRecoveryComposeStructure(
  config,
  { external = false } = {},
) {
  if (!isObject(config)) {
    throw new DeploymentContractError("A rendered recovery model is required.");
  }

  const services = isObject(config.services) ? config.services : {};
  const backup = isObject(services[BACKUP_SERVICE])
    ? services[BACKUP_SERVICE]
    : {};
  const environment = isObject(backup.environment) ? backup.environment : {};
  const restoreDatabase = isObject(services[RESTORE_DATABASE_SERVICE])
    ? services[RESTORE_DATABASE_SERVICE]
    : {};
  const restoreCheck = isObject(services[RESTORE_CHECK_SERVICE])
    ? services[RESTORE_CHECK_SERVICE]
    : {};

  return [
    {
      name: "backup-service-is-present",
      passed: isObject(services[BACKUP_SERVICE]),
    },
    {
      name: "backup-is-opt-in",
      passed: arraysEqual(backup.profiles, [RECOVERY_PROFILE]),
    },
    {
      name: "backup-is-one-shot",
      passed: backup.restart === "no",
    },
    {
      name: "backup-uses-pinned-recovery-image",
      passed: backup.image === RECOVERY_IMAGE,
    },
    {
      name: "backup-entrypoint-is-fixed",
      passed: arraysEqual(backup.entrypoint, BACKUP_ENTRYPOINT),
    },
    {
      name: "backup-has-no-ports",
      passed: toArray(backup.ports).length === 0,
    },
    {
      name: "backup-runs-as-non-root",
      passed: isNonRootUser(backup.user),
    },
    {
      name: "backup-root-filesystem-is-read-only",
      passed: backup.read_only === true,
    },
    {
      name: "backup-forbids-new-privileges",
      passed: toArray(backup.security_opt).includes("no-new-privileges:true"),
    },
    {
      name: "backup-drops-all-capabilities",
      passed:
        toArray(backup.cap_drop).length === 1 &&
        backup.cap_drop[0].toUpperCase() === "ALL",
    },
    {
      name: "backup-has-bounded-tmpfs",
      passed: toArray(backup.tmpfs).some(
        (entry) =>
          typeof entry === "string" &&
          entry.startsWith("/tmp:") &&
          /(?:^|[:,])size=[1-9][0-9]*[kmg](?:,|$)/iu.test(entry),
      ),
    },
    {
      name: "backup-output-is-a-controlled-bind",
      passed: hasExactBind(backup, BACKUP_TARGET, { readOnly: false }),
    },
    {
      name: "backup-scripts-are-read-only",
      passed: hasExactBind(backup, SCRIPT_TARGET, { readOnly: true }),
    },
    {
      name: "backup-reads-persistent-media-only",
      passed: hasExactMediaVolume(config, backup),
    },
    {
      name: "backup-secret-is-file-backed-and-wired",
      passed: hasFileBackedPasswordSecret(config, backup),
    },
    {
      name: "backup-environment-is-complete",
      passed:
        Object.entries(REQUIRED_ENVIRONMENT).every(
          ([key, value]) => environment[key] === value,
        ) &&
        [
          "LEGIVUM_IMAGE_REFERENCE",
          "PGDATABASE",
          "PGHOST",
          "PGPORT",
          "PGUSER",
        ].every((key) => isNonEmptyString(environment[key])),
    },
    external
      ? {
          name: "external-backup-has-no-database-service",
          passed:
            !Object.hasOwn(services, DATABASE_SERVICE) &&
            dependencyCondition(backup, DATABASE_SERVICE) === undefined,
        }
      : {
          name: "bundled-backup-waits-for-database-health",
          passed:
            isObject(services[DATABASE_SERVICE]) &&
            dependencyCondition(backup, DATABASE_SERVICE) === "service_healthy",
        },
    {
      name: "restore-services-are-present",
      passed:
        isObject(services[RESTORE_DATABASE_SERVICE]) &&
        isObject(services[RESTORE_CHECK_SERVICE]),
    },
    {
      name: "restore-database-is-ephemeral-and-unpublished",
      passed:
        restoreDatabase.image === RECOVERY_IMAGE &&
        arraysEqual(restoreDatabase.profiles, [RECOVERY_PROFILE]) &&
        restoreDatabase.restart === "no" &&
        toArray(restoreDatabase.ports).length === 0 &&
        toArray(restoreDatabase.volumes).length === 0 &&
        isExactTmpfsTarget(restoreDatabase, "/var/lib/postgresql", "256m"),
    },
    {
      name: "restore-database-is-hardened",
      passed: isHardenedService(restoreDatabase),
    },
    {
      name: "restore-database-secret-is-wired",
      passed: consumesPasswordSecret(restoreDatabase),
    },
    {
      name: "restore-check-target-is-fixed",
      passed:
        restoreCheck.image === RECOVERY_IMAGE &&
        arraysEqual(restoreCheck.profiles, [RECOVERY_PROFILE]) &&
        arraysEqual(restoreCheck.entrypoint, [
          `${SCRIPT_TARGET}/restore-check.sh`,
        ]) &&
        restoreCheck.environment?.PGHOST === RESTORE_DATABASE_SERVICE &&
        restoreCheck.environment?.PGPORT === "5432" &&
        restoreCheck.environment?.PGDATABASE === "legivum_restore" &&
        restoreCheck.environment?.PGUSER === "postgres" &&
        dependencyCondition(restoreCheck, RESTORE_DATABASE_SERVICE) ===
          "service_healthy",
    },
    {
      name: "restore-check-is-hardened-and-unpublished",
      passed:
        restoreCheck.restart === "no" &&
        toArray(restoreCheck.ports).length === 0 &&
        isHardenedService(restoreCheck),
    },
    {
      name: "restore-check-mounts-artifacts-and-scripts-read-only",
      passed:
        hasExactBind(restoreCheck, BACKUP_TARGET, { readOnly: true }) &&
        hasExactBind(restoreCheck, SCRIPT_TARGET, { readOnly: true }),
    },
    {
      name: "restore-check-uses-isolated-media-tmpfs",
      passed:
        restoreCheck.environment?.LEGIVUM_RESTORE_MEDIA_ROOT ===
          "/restored-media" &&
        isExactTmpfsTarget(restoreCheck, "/restored-media", "1100m") &&
        !toArray(restoreCheck.volumes).some(
          (mount) => isObject(mount) && mount.target === "/restored-media",
        ),
    },
    {
      name: "restore-check-secret-is-wired",
      passed:
        restoreCheck.environment?.LEGIVUM_POSTGRES_PASSWORD_FILE ===
          PASSWORD_TARGET && consumesPasswordSecret(restoreCheck),
    },
    {
      name: "restore-services-use-an-isolated-internal-network",
      passed: recoveryNetworkIsIsolated(config, services),
    },
  ];
}

function recoveryNetworkIsIsolated(config, services) {
  const networkName = "recovery-internal";
  if (config.networks?.[networkName]?.internal !== true) {
    return false;
  }
  return Object.entries(services).every(([name, service]) => {
    const attached = Array.isArray(service.networks)
      ? service.networks.includes(networkName)
      : isObject(service.networks) &&
        Object.hasOwn(service.networks, networkName);
    return [RESTORE_DATABASE_SERVICE, RESTORE_CHECK_SERVICE].includes(name)
      ? attached
      : !attached;
  });
}

function isHardenedService(service) {
  return (
    isNonRootUser(service.user) &&
    service.read_only === true &&
    toArray(service.security_opt).includes("no-new-privileges:true") &&
    toArray(service.cap_drop).length === 1 &&
    service.cap_drop[0].toUpperCase() === "ALL" &&
    toArray(service.tmpfs).some(
      (entry) => typeof entry === "string" && entry.startsWith("/tmp:"),
    )
  );
}

function isExactTmpfsTarget(service, target, size) {
  return toArray(service.tmpfs).some(
    (entry) =>
      typeof entry === "string" &&
      entry.startsWith(`${target}:`) &&
      entry.includes(`:size=${size}`),
  );
}

function consumesPasswordSecret(service) {
  return toArray(service.secrets).some(
    (entry) =>
      isObject(entry) &&
      entry.source === PASSWORD_SECRET &&
      (entry.target === PASSWORD_SECRET || entry.target === PASSWORD_TARGET),
  );
}

function hasExactBind(service, target, { readOnly }) {
  const matches = toArray(service.volumes).filter(
    (mount) => isObject(mount) && mount.target === target,
  );
  if (matches.length !== 1) {
    return false;
  }
  const mount = matches[0];
  return (
    mount.type === "bind" &&
    isAbsolutePath(mount.source) &&
    (readOnly ? mount.read_only === true : mount.read_only !== true) &&
    mount.bind?.create_host_path !== true
  );
}

function hasExactMediaVolume(config, backup) {
  const mounts = toArray(backup.volumes).filter(
    (mount) => isObject(mount) && mount.target === MEDIA_TARGET,
  );
  return (
    mounts.length === 1 &&
    mounts[0].type === "volume" &&
    mounts[0].read_only === true &&
    typeof mounts[0].source === "string" &&
    Object.hasOwn(config.volumes ?? {}, mounts[0].source) &&
    toArray(config.services?.app?.volumes).some(
      (mount) =>
        isObject(mount) &&
        mount.type === "volume" &&
        mount.source === mounts[0].source &&
        mount.target === "/var/lib/legivum/media",
    )
  );
}

function hasFileBackedPasswordSecret(config, service) {
  const secret = config.secrets?.[PASSWORD_SECRET];
  const mount = toArray(service.secrets).find(
    (entry) => isObject(entry) && entry.source === PASSWORD_SECRET,
  );
  return (
    isObject(secret) &&
    isAbsolutePath(secret.file) &&
    isObject(mount) &&
    (mount.target === PASSWORD_SECRET || mount.target === PASSWORD_TARGET)
  );
}

function dependencyCondition(service, dependency) {
  const value = service.depends_on?.[dependency];
  return isObject(value) ? value.condition : undefined;
}

function isNonRootUser(user) {
  if (typeof user !== "string" || user.length === 0) {
    return false;
  }
  const uid = user.split(":", 1)[0];
  return uid !== "0" && uid.toLowerCase() !== "root";
}

function isAbsolutePath(value) {
  return typeof value === "string" && value.startsWith("/");
}

function isNonEmptyString(value) {
  return typeof value === "string" && value.length > 0;
}

function arraysEqual(left, right) {
  return (
    Array.isArray(left) &&
    left.length === right.length &&
    left.every((entry, index) => entry === right[index])
  );
}

function isObject(value) {
  return value !== null && typeof value === "object" && !Array.isArray(value);
}

function toArray(value) {
  return Array.isArray(value) ? value : [];
}
