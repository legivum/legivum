import { DeploymentContractError } from "./contract.mjs";

export const DATABASE_SERVICE = "database";
export const MIGRATE_SERVICE = "migrate";
export const APP_SERVICE = "app";
export const ADMIN_SERVICE = "admin";
export const SECRET_ENVIRONMENT_KEY = "ConnectionStrings__Database_FILE";
export const ORIGIN_ENVIRONMENT_KEY = "LEGIVUM_ORIGIN";
// The published Migrator artifact lives under `migrator/` in the image, so the
// one-shot command must target that exact path. A bare `Legivum.Migrator.dll`
// resolves against the Host working directory and fails at runtime.
export const MIGRATOR_COMMAND = "migrator/Legivum.Migrator.dll";
// The published Management artifact lives under `management/` in the image. The
// admin one-shot service uses this as its entrypoint so that
// `docker compose run --rm admin setup-link` appends the user verb (`setup-link`)
// to a fixed Management invocation. A Host entrypoint would misroute the verb.
export const MANAGEMENT_ENTRYPOINT = Object.freeze([
  "dotnet",
  "management/Legivum.Management.dll",
]);
export const ADMIN_PROFILE = "admin";
// The Host persists the ASP.NET Core Data Protection key ring here so issued
// cookies and antiforgery tokens survive container replacement and restarts.
// The named volume is mounted at exactly this path and only into the app.
export const DATA_PROTECTION_MOUNT_PATH =
  "/var/lib/legivum/data-protection-keys";
// PostgreSQL 18+ images store data in a major-version subdirectory and refuse
// a volume mounted directly at `/var/lib/postgresql/data`; the named volume is
// mounted one level up so it captures the versioned data directory.
export const POSTGRES_DATA_PATH = "/var/lib/postgresql";

// The runtime image ships no curl or wget, so the app healthcheck runs the Host
// binary's own dependency-free `--health-check` probe. The rendered command and
// its timing must match `compose.yaml` exactly; a merely-present healthcheck
// (or the classic `["CMD","true"]` no-op) must not satisfy the contract.
export const APP_HEALTHCHECK_COMMAND = Object.freeze([
  "CMD",
  "dotnet",
  "Legivum.Host.dll",
  "--health-check",
]);
export const APP_HEALTHCHECK_TIMING = Object.freeze({
  intervalMs: 5_000,
  timeoutMs: 10_000,
  retries: 12,
  startPeriodMs: 40_000,
});

const LOOPBACK_ADDRESS = "127.0.0.1";
const DIGEST_PATTERN = /@sha256:[0-9a-f]{64}$/;

// Evaluates the rendered `docker compose config` model against the hardened
// self-host contract. Every requirement is a named boolean so a single failed
// assertion is visible and cannot be masked.
export function evaluateComposeStructure(config) {
  if (config === null || typeof config !== "object") {
    throw new DeploymentContractError("A rendered compose model is required.");
  }

  const services = config.services ?? {};
  const database = services[DATABASE_SERVICE] ?? {};
  const migrate = services[MIGRATE_SERVICE] ?? {};
  const app = services[APP_SERVICE] ?? {};

  const appImage = typeof app.image === "string" ? app.image : "";
  const migrateImage = typeof migrate.image === "string" ? migrate.image : "";
  const secretName = firstSecretName(app);

  return [
    {
      name: "required-services-are-present",
      passed:
        isObject(services[DATABASE_SERVICE]) &&
        isObject(services[MIGRATE_SERVICE]) &&
        isObject(services[APP_SERVICE]),
    },
    {
      name: "database-has-healthcheck",
      passed: isObject(database.healthcheck) && hasTest(database.healthcheck),
    },
    {
      name: "migrate-waits-for-database-health",
      passed:
        dependencyCondition(migrate, DATABASE_SERVICE) === "service_healthy",
    },
    {
      name: "app-waits-for-database-health",
      passed: dependencyCondition(app, DATABASE_SERVICE) === "service_healthy",
    },
    {
      name: "app-waits-for-migrate-completion",
      passed:
        dependencyCondition(app, MIGRATE_SERVICE) ===
        "service_completed_successfully",
    },
    {
      name: "migrate-is-one-shot",
      passed: migrate.restart === "no" && targetsMigrator(migrate),
    },
    {
      name: "app-and-migrate-share-image",
      passed:
        appImage.length > 0 &&
        appImage === migrateImage &&
        isImmutableImageReference(appImage),
    },
    {
      name: "database-is-not-published",
      passed: publishedPorts(database).length === 0,
    },
    {
      name: "app-is-published-on-loopback-only",
      passed:
        publishedPorts(app).length > 0 &&
        publishedPorts(app).every((port) => port.host_ip === LOOPBACK_ADDRESS),
    },
    {
      name: "app-runs-as-non-root",
      passed: isNonRootUser(app.user),
    },
    {
      name: "app-root-filesystem-is-read-only",
      passed: app.read_only === true,
    },
    {
      name: "app-forbids-new-privileges",
      passed: toArray(app.security_opt).includes("no-new-privileges:true"),
    },
    {
      name: "app-drops-all-capabilities",
      passed: dropsAllCapabilities(app.cap_drop),
    },
    {
      name: "app-has-bounded-tmpfs",
      passed: hasBoundedTmpfs(app.tmpfs),
    },
    {
      name: "app-has-healthcheck",
      passed: hasExactAppHealthcheck(app.healthcheck),
    },
    {
      name: "database-uses-named-volume",
      passed: usesNamedDataVolume(database, config.volumes),
    },
    {
      name: "secret-is-sourced-from-a-file",
      passed:
        secretName !== null &&
        typeof config.secrets?.[secretName]?.file === "string" &&
        config.secrets[secretName].file.length > 0,
    },
    {
      name: "secret-file-is-wired-to-services",
      passed:
        secretName !== null &&
        consumesSecret(app, secretName) &&
        consumesSecret(migrate, secretName),
    },
    ...adminAndKeyRingAssertions(config, services, appImage, secretName),
    {
      name: "admin-waits-for-database-health",
      passed:
        dependencyCondition(services[ADMIN_SERVICE] ?? {}, DATABASE_SERVICE) ===
        "service_healthy",
    },
  ];
}

// Evaluates the supported external-PostgreSQL topology. It intentionally has
// no database service: the operator supplies only the connection-string
// secret, while the same one-shot migrator must still succeed before the
// hardened application starts.
export function evaluateExternalDatabaseComposeStructure(config) {
  if (config === null || typeof config !== "object") {
    throw new DeploymentContractError("A rendered compose model is required.");
  }

  const services = config.services ?? {};
  const migrate = services[MIGRATE_SERVICE] ?? {};
  const app = services[APP_SERVICE] ?? {};
  const appImage = typeof app.image === "string" ? app.image : "";
  const migrateImage = typeof migrate.image === "string" ? migrate.image : "";
  const secretName = firstSecretName(app);

  return [
    {
      name: "required-external-services-are-present",
      passed:
        isObject(services[MIGRATE_SERVICE]) && isObject(services[APP_SERVICE]),
    },
    {
      name: "external-database-service-is-absent",
      passed: !Object.hasOwn(services, DATABASE_SERVICE),
    },
    {
      name: "migrate-has-no-bundled-database-dependency",
      passed: hasNoDependency(migrate, DATABASE_SERVICE),
    },
    {
      name: "app-has-no-bundled-database-dependency",
      passed: hasNoDependency(app, DATABASE_SERVICE),
    },
    {
      name: "app-waits-for-migrate-completion",
      passed:
        dependencyCondition(app, MIGRATE_SERVICE) ===
        "service_completed_successfully",
    },
    {
      name: "migrate-is-one-shot",
      passed: migrate.restart === "no" && targetsMigrator(migrate),
    },
    {
      name: "app-and-migrate-share-image",
      passed:
        appImage.length > 0 &&
        appImage === migrateImage &&
        isImmutableImageReference(appImage),
    },
    {
      name: "app-is-published-on-loopback-only",
      passed:
        publishedPorts(app).length > 0 &&
        publishedPorts(app).every((port) => port.host_ip === LOOPBACK_ADDRESS),
    },
    {
      name: "app-and-migrate-run-as-non-root",
      passed: isNonRootUser(app.user) && isNonRootUser(migrate.user),
    },
    {
      name: "app-and-migrate-root-filesystems-are-read-only",
      passed: app.read_only === true && migrate.read_only === true,
    },
    {
      name: "app-and-migrate-forbid-new-privileges",
      passed:
        toArray(app.security_opt).includes("no-new-privileges:true") &&
        toArray(migrate.security_opt).includes("no-new-privileges:true"),
    },
    {
      name: "app-and-migrate-drop-all-capabilities",
      passed:
        dropsAllCapabilities(app.cap_drop) &&
        dropsAllCapabilities(migrate.cap_drop),
    },
    {
      name: "app-and-migrate-have-bounded-tmpfs",
      passed: hasBoundedTmpfs(app.tmpfs) && hasBoundedTmpfs(migrate.tmpfs),
    },
    {
      name: "app-has-healthcheck",
      passed: hasExactAppHealthcheck(app.healthcheck),
    },
    {
      name: "secret-is-sourced-from-a-file",
      passed:
        secretName !== null &&
        typeof config.secrets?.[secretName]?.file === "string" &&
        config.secrets[secretName].file.length > 0,
    },
    {
      name: "secret-file-is-wired-to-services",
      passed:
        secretName !== null &&
        consumesSecret(app, secretName) &&
        consumesSecret(migrate, secretName),
    },
    ...adminAndKeyRingAssertions(config, services, appImage, secretName),
    {
      name: "admin-has-no-bundled-database-dependency",
      passed: hasNoDependency(services[ADMIN_SERVICE] ?? {}, DATABASE_SERVICE),
    },
  ];
}

// Confirms the secret value never appears in a rendered artifact (config text,
// logs, or JSON). The path may be present; the value must not be.
export function assertNoSecretCanary(rendered, canary) {
  if (typeof rendered !== "string") {
    throw new DeploymentContractError(
      "A rendered string is required for canary scanning.",
    );
  }
  if (typeof canary !== "string" || canary.length === 0) {
    throw new DeploymentContractError("A non-empty secret canary is required.");
  }
  if (rendered.includes(canary)) {
    throw new DeploymentContractError(
      "The rendered artifact leaked the secret canary value.",
    );
  }
  return true;
}

// The opt-in one-shot admin service and the persisted Data Protection key ring
// share one contract across both topologies. The admin service reuses the same
// immutable image and full hardening model, exposes no ports, carries the
// connection secret and canonical origin, and is entered through the fixed
// Management entrypoint so the user verb is preserved. The key-ring volume is
// mounted at the exact runtime path and, to keep a compromise from spreading,
// only into the long-lived app.
function adminAndKeyRingAssertions(config, services, appImage, secretName) {
  const admin = services[ADMIN_SERVICE] ?? {};
  const adminImage = typeof admin.image === "string" ? admin.image : "";
  const app = services[APP_SERVICE] ?? {};

  return [
    {
      name: "admin-service-is-present",
      passed: isObject(services[ADMIN_SERVICE]),
    },
    {
      name: "admin-is-opt-in",
      passed: toArray(admin.profiles).includes(ADMIN_PROFILE),
    },
    {
      name: "admin-entrypoint-preserves-user-argument",
      passed: arraysEqual(admin.entrypoint, MANAGEMENT_ENTRYPOINT),
    },
    {
      name: "admin-is-one-shot",
      passed: admin.restart === "no",
    },
    {
      name: "admin-shares-image",
      passed:
        adminImage.length > 0 &&
        adminImage === appImage &&
        isImmutableImageReference(adminImage),
    },
    {
      name: "admin-has-no-ports",
      passed: publishedPorts(admin).length === 0,
    },
    {
      name: "admin-runs-as-non-root",
      passed: isNonRootUser(admin.user),
    },
    {
      name: "admin-root-filesystem-is-read-only",
      passed: admin.read_only === true,
    },
    {
      name: "admin-forbids-new-privileges",
      passed: toArray(admin.security_opt).includes("no-new-privileges:true"),
    },
    {
      name: "admin-drops-all-capabilities",
      passed: dropsAllCapabilities(admin.cap_drop),
    },
    {
      name: "admin-has-bounded-tmpfs",
      passed: hasBoundedTmpfs(admin.tmpfs),
    },
    {
      name: "admin-receives-secret-file",
      passed: secretName !== null && consumesSecret(admin, secretName),
    },
    {
      name: "admin-receives-canonical-origin",
      passed: hasNonEmptyEnv(admin, ORIGIN_ENVIRONMENT_KEY),
    },
    {
      name: "app-and-admin-share-canonical-origin",
      passed:
        hasNonEmptyEnv(app, ORIGIN_ENVIRONMENT_KEY) &&
        app.environment[ORIGIN_ENVIRONMENT_KEY] ===
          admin.environment?.[ORIGIN_ENVIRONMENT_KEY],
    },
    {
      name: "app-persists-data-protection-keys",
      passed: mountsDataProtectionVolume(app, config.volumes),
    },
    {
      name: "data-protection-volume-is-app-only",
      passed: dataProtectionMountedOnlyByApp(services),
    },
  ];
}

function hasNonEmptyEnv(service, key) {
  const environment = service.environment;
  return (
    isObject(environment) &&
    typeof environment[key] === "string" &&
    environment[key].length > 0
  );
}

function mountsDataProtectionVolume(service, volumes) {
  const named = isObject(volumes) ? volumes : {};
  return toArray(service.volumes).some(
    (mount) =>
      isObject(mount) &&
      mount.type === "volume" &&
      mount.target === DATA_PROTECTION_MOUNT_PATH &&
      typeof mount.source === "string" &&
      Object.hasOwn(named, mount.source),
  );
}

function targetsDataProtectionPath(service) {
  return toArray(service.volumes).some(
    (mount) => isObject(mount) && mount.target === DATA_PROTECTION_MOUNT_PATH,
  );
}

function dataProtectionMountedOnlyByApp(services) {
  return Object.entries(services).every(
    ([name, service]) =>
      name === APP_SERVICE || !targetsDataProtectionPath(service ?? {}),
  );
}

function isObject(value) {
  return value !== null && typeof value === "object" && !Array.isArray(value);
}

function toArray(value) {
  return Array.isArray(value) ? value : [];
}

function hasTest(healthcheck) {
  const test = healthcheck.test;
  return (
    (Array.isArray(test) && test.length > 0) ||
    (typeof test === "string" && test.length > 0)
  );
}

// The app healthcheck must be the exact rendered host probe command AND the
// exact bounded timing model from `compose.yaml`; anything else is rejected.
function hasExactAppHealthcheck(healthcheck) {
  if (!isObject(healthcheck)) {
    return false;
  }
  if (!arraysEqual(healthcheck.test, APP_HEALTHCHECK_COMMAND)) {
    return false;
  }
  return (
    durationMs(healthcheck.interval) === APP_HEALTHCHECK_TIMING.intervalMs &&
    durationMs(healthcheck.timeout) === APP_HEALTHCHECK_TIMING.timeoutMs &&
    healthcheck.retries === APP_HEALTHCHECK_TIMING.retries &&
    durationMs(healthcheck.start_period) === APP_HEALTHCHECK_TIMING.startPeriodMs
  );
}

function arraysEqual(actual, expected) {
  return (
    Array.isArray(actual) &&
    actual.length === expected.length &&
    actual.every((value, index) => value === expected[index])
  );
}

// Parses a rendered compose duration into milliseconds. `docker compose config`
// emits Go-style strings such as "5s" or "40s"; a bare integer (nanoseconds)
// and compound values like "1m30s" are also accepted. Returns NaN for anything
// unparseable so a malformed timing never silently satisfies the contract.
function durationMs(value) {
  if (typeof value === "number" && Number.isFinite(value)) {
    return value / 1e6;
  }
  if (typeof value !== "string") {
    return Number.NaN;
  }
  const trimmed = value.trim();
  if (trimmed.length === 0) {
    return Number.NaN;
  }
  if (/^\d+$/.test(trimmed)) {
    return Number(trimmed) / 1e6;
  }
  const unitMs = {
    ns: 1e-6,
    us: 1e-3,
    "µs": 1e-3,
    ms: 1,
    s: 1000,
    m: 60_000,
    h: 3_600_000,
  };
  const pattern = /(\d+(?:\.\d+)?)(ns|us|µs|ms|s|m|h)/g;
  let total = 0;
  let consumed = 0;
  let matched = false;
  let match;
  while ((match = pattern.exec(trimmed)) !== null) {
    matched = true;
    consumed += match[0].length;
    total += Number(match[1]) * unitMs[match[2]];
  }
  return matched && consumed === trimmed.length ? total : Number.NaN;
}

function dependencyCondition(service, dependency) {
  const dependsOn = service.depends_on;
  if (!isObject(dependsOn) || !isObject(dependsOn[dependency])) {
    return null;
  }
  return dependsOn[dependency].condition ?? null;
}

function hasNoDependency(service, dependency) {
  const dependsOn = service.depends_on;
  return (
    dependsOn === undefined ||
    (isObject(dependsOn) && !Object.hasOwn(dependsOn, dependency))
  );
}

function targetsMigrator(service) {
  const command = service.command;
  if (typeof command === "string") {
    return command === MIGRATOR_COMMAND;
  }
  return (
    Array.isArray(command) &&
    command.length === 1 &&
    command[0] === MIGRATOR_COMMAND
  );
}

// A reference is immutable when it is digest-pinned (`@sha256:<64 hex>`,
// optionally with a tag) or carries an explicit non-`latest` tag. Untagged,
// `latest`, and malformed-digest references are mutable and rejected.
function isImmutableImageReference(image) {
  if (DIGEST_PATTERN.test(image)) {
    return true;
  }
  if (image.includes("@")) {
    // An `@` without a valid sha256 digest is malformed.
    return false;
  }
  const reference = image.split("/").at(-1);
  const separator = reference.lastIndexOf(":");
  if (separator <= 0) {
    return false;
  }
  const tag = reference.slice(separator + 1);
  return tag.length > 0 && tag !== "latest";
}

function publishedPorts(service) {
  return toArray(service.ports).filter((port) => isObject(port));
}

function isNonRootUser(user) {
  if (typeof user !== "string" || user.trim().length === 0) {
    return false;
  }
  const trimmed = user.trim();
  return (
    trimmed !== "0" &&
    trimmed !== "root" &&
    !trimmed.startsWith("0:") &&
    !trimmed.startsWith("root:")
  );
}

function dropsAllCapabilities(capDrop) {
  return toArray(capDrop).some(
    (capability) => String(capability).toUpperCase() === "ALL",
  );
}

function hasBoundedTmpfs(tmpfs) {
  const entries = toArray(tmpfs);
  if (entries.length === 0) {
    return false;
  }
  return entries.every((entry) => /[:,]size=\s*\d/i.test(String(entry)));
}

function usesNamedDataVolume(database, volumes) {
  const named = isObject(volumes) ? volumes : {};
  return toArray(database.volumes).some(
    (mount) =>
      isObject(mount) &&
      mount.type === "volume" &&
      mount.target === POSTGRES_DATA_PATH &&
      typeof mount.source === "string" &&
      Object.hasOwn(named, mount.source),
  );
}

function firstSecretName(service) {
  const secrets = toArray(service.secrets);
  for (const secret of secrets) {
    if (isObject(secret) && typeof secret.source === "string") {
      return secret.source;
    }
  }
  return null;
}

function consumesSecret(service, secretName) {
  const target = toArray(service.secrets).find(
    (secret) => isObject(secret) && secret.source === secretName,
  )?.target;
  if (typeof target !== "string" || target.length === 0) {
    return false;
  }
  const environment = service.environment;
  return (
    isObject(environment) && environment[SECRET_ENVIRONMENT_KEY] === target
  );
}
