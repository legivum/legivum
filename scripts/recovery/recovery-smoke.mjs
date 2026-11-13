import { randomBytes } from "node:crypto";
import { chmod, mkdir, readdir, writeFile } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";

import {
  DeploymentContractError,
  combineFailures,
  runBoundedProcess,
  safeFailureMessage,
  summarizeProcessResult,
  withTemporaryDirectory,
} from "../deployment/contract.mjs";
import {
  decodeJsonBody,
  parseSetupLink,
  sendHttp,
} from "../deployment/lifecycle.mjs";
import { createSecretRegistry } from "../deployment/secrets.mjs";
import {
  assertCoverWriteBlocked,
  assertRestoredCover,
  createCoverScenario,
} from "./cover-smoke.mjs";
import {
  assertBackupDeadline,
  assertLostBackupLock,
  backupWithContention,
} from "./snapshot-smoke.mjs";
import { assertRestoreGuards } from "./restore-smoke.mjs";

const repositoryRoot = path.resolve(
  path.dirname(fileURLToPath(import.meta.url)),
  "../..",
);
const PROCESS_TIMEOUT_MS = 3 * 60 * 1000;
const BUILD_TIMEOUT_MS = 15 * 60 * 1000;

async function pullLibraries(origin, cookie, cursor, expectedStatus = 200) {
  const response = await sendHttp({
    url: `${origin}/api/v1/sync/libraries${cursor === undefined ? "" : `?cursor=${encodeURIComponent(cursor)}`}`,
    headers: { Cookie: cookie },
    timeoutMs: 15_000,
  });
  if (response.status !== expectedStatus)
    throw new DeploymentContractError(
      "The recovery library pull returned an unexpected status.",
    );
  return decodeJsonBody(response.text);
}

function registerPullCursor(body, registry, label) {
  if (
    typeof body.nextCursor !== "string" ||
    body.nextCursor.length === 0 ||
    body.nextCursor.length > 2048
  )
    throw new DeploymentContractError(
      "The recovery library pull returned no bounded cursor.",
    );
  registry.register(label, body.nextCursor);
  return body.nextCursor;
}

async function readyPull(origin, cookie, registry, label, expected) {
  const baseline = await pullLibraries(origin, cookie);
  const baselineCursor = registerPullCursor(
    baseline,
    registry,
    `${label}-baseline`,
  );
  if (
    baseline.phase !== "Baseline" ||
    baseline.hasMore !== true ||
    baseline.offlineAccessExpiresAt !== null
  )
    throw new DeploymentContractError(
      "The recovery baseline omitted mandatory catch-up.",
    );
  if (
    expected !== undefined &&
    (baseline.items.length !== 1 ||
      baseline.items[0].version !== expected.version ||
      baseline.items[0].library?.role !== expected.role)
  )
    throw new DeploymentContractError(
      "The restored library baseline differs from the reused version fixture.",
    );
  const changes = await pullLibraries(origin, cookie, baselineCursor);
  if (
    changes.phase !== "Changes" ||
    changes.hasMore !== false ||
    typeof changes.offlineAccessExpiresAt !== "string"
  )
    throw new DeploymentContractError(
      "The recovery library pull did not finish catch-up.",
    );
  return registerPullCursor(changes, registry, `${label}-ready`);
}

const fixtureSql = `
INSERT INTO identity.accounts
  (id, username, normalized_username, status, is_instance_admin, security_stamp, created_at, updated_at)
VALUES
  ('11111111-1111-7111-8111-111111111111', 'RecoveryOwner', 'RECOVERYOWNER', 'Active', TRUE,
   '11111111-1111-4111-8111-111111111111', '2026-08-26T10:00:00Z', '2026-08-26T10:00:00Z'),
  ('22222222-2222-7222-8222-222222222222', 'RecoveryViewer', 'RECOVERYVIEWER', 'Active', FALSE,
   '22222222-2222-4222-8222-222222222222', '2026-08-26T10:00:00Z', '2026-08-26T10:00:00Z');
INSERT INTO libraries.libraries
  (id, name, description, is_visible_on_profile, created_by_account_id,
   creation_request_id, created_at, updated_at)
VALUES
  ('33333333-3333-7333-8333-333333333333', 'Recovery Library', 'Round-trip fixture', TRUE,
   '11111111-1111-7111-8111-111111111111', '33333333-3333-4333-8333-333333333333',
   '2026-08-26T10:01:00Z', '2026-08-26T10:01:00Z');
INSERT INTO libraries.library_memberships (library_id, account_id, role, joined_at)
VALUES
  ('33333333-3333-7333-8333-333333333333', '11111111-1111-7111-8111-111111111111', 'Owner', '2026-08-26T10:01:00Z'),
  ('33333333-3333-7333-8333-333333333333', '22222222-2222-7222-8222-222222222222', 'Viewer', '2026-08-26T10:02:00Z');
INSERT INTO catalog.works (id, scope, owner_library_id, scope_key, provenance, created_at, updated_at)
VALUES ('44444444-4444-7444-8444-444444444444', 'Library',
  '33333333-3333-7333-8333-333333333333', '33333333-3333-7333-8333-333333333333',
  'Manual', '2026-08-26T10:03:00Z', '2026-08-26T10:03:00Z');
INSERT INTO catalog.work_titles (id, work_id, scope_key, kind, value, language, position)
VALUES ('45454545-4545-7454-8454-454545454545', '44444444-4444-7444-8444-444444444444',
  '33333333-3333-7333-8333-333333333333', 'Preferred', 'Recovery Book', 'en', 0);
INSERT INTO catalog.editions
  (id, work_id, scope, owner_library_id, scope_key, provenance, printed_title, language,
   publisher, publication_year, edition_number, format, page_count, created_at, updated_at)
VALUES ('55555555-5555-7555-8555-555555555555', '44444444-4444-7444-8444-444444444444',
  'Library', '33333333-3333-7333-8333-333333333333', '33333333-3333-7333-8333-333333333333',
  'Manual', 'Recovery Book', 'en', 'Legivum Test Press', 2026, 1, 'Print', 321,
  '2026-08-26T10:04:00Z', '2026-08-26T10:04:00Z');
INSERT INTO catalog.library_editions
  (id, library_id, edition_id, edition_scope_key, edition_format, revision, created_at)
VALUES ('66666666-6666-7666-8666-666666666666', '33333333-3333-7333-8333-333333333333',
  '55555555-5555-7555-8555-555555555555', '33333333-3333-7333-8333-333333333333',
  'Print', 1, '2026-08-26T10:05:00Z');
INSERT INTO libraries.copies
  (id, library_id, catalog_entry_id, catalog_format, created_by_account_id, creation_request_id,
   request_fingerprint, medium, state, condition, note, hide_from_public, revision,
   created_at, updated_at)
VALUES ('77777777-7777-7777-8777-777777777777', '33333333-3333-7333-8333-333333333333',
  '66666666-6666-7666-8666-666666666666', 'Print', '11111111-1111-7111-8111-111111111111',
  '77777777-7777-4777-8777-777777777777', decode(repeat('7a', 32), 'hex'),
  'Physical', 'Active', 'Good', 'Recovery copy', TRUE, 1,
  '2026-08-26T10:06:00Z', '2026-08-26T10:06:00Z');
INSERT INTO reading.readings (id, account_id, work_id, title_snapshot, created_at, updated_at)
VALUES ('88888888-8888-7888-8888-888888888888', '11111111-1111-7111-8111-111111111111',
  '44444444-4444-7444-8444-444444444444', 'Recovery Book',
  '2026-08-26T10:07:00Z', '2026-08-26T10:07:00Z');
INSERT INTO reading.attempts
  (id, reading_id, edition_id, copy_id, status, started_on, revision, progress_sequence, created_at, updated_at)
VALUES ('99999999-9999-7999-8999-999999999999', '88888888-8888-7888-8888-888888888888',
  '55555555-5555-7555-8555-555555555555', '77777777-7777-7777-8777-777777777777',
  'Paused', '2026-08-26', 1, 1, '2026-08-26T10:08:00Z', '2026-08-26T10:08:00Z');
INSERT INTO reading.progress_observations
  (id, attempt_id, ordinal, unit, value, occurred_at, recorded_at)
VALUES ('aaaaaaaa-aaaa-7aaa-8aaa-aaaaaaaaaaaa', '99999999-9999-7999-8999-999999999999',
  1, 'Page', 42, '2026-08-26T10:09:00Z', '2026-08-26T10:09:00Z');
INSERT INTO reading.sessions
  (id, account_id, reading_id, started_at, ended_at, time_zone_id, utc_offset_minutes,
   note, source, revision, created_at, updated_at)
VALUES ('bbbbbbbb-bbbb-7bbb-8bbb-bbbbbbbbbbbb', '11111111-1111-7111-8111-111111111111',
  '88888888-8888-7888-8888-888888888888', '2026-08-26T10:10:00Z', '2026-08-26T10:40:00Z',
  'UTC', 0, 'Recovery session', 'Web', 1, '2026-08-26T10:10:00Z', '2026-08-26T10:40:00Z');
`;

const fingerprintSql = `
SELECT concat_ws('|',
  (SELECT count(*) FROM operations."__EFMigrationsHistory"),
  (SELECT string_agg(username || ':' || status, ',' ORDER BY username) FROM identity.accounts WHERE username LIKE 'Recovery%'),
  (SELECT string_agg(name || ':' || coalesce(description, '') || ':' || is_visible_on_profile, ',' ORDER BY id) FROM libraries.libraries),
  (SELECT string_agg(role, ',' ORDER BY role) FROM libraries.library_memberships),
  (SELECT md5(coalesce(string_agg(account_id::text || ':' || current_version || ':' || purged_through_version, ',' ORDER BY account_id), '')) FROM libraries.account_library_sync_states),
  (SELECT md5(coalesce(string_agg(account_id::text || ':' || library_id::text || ':' || version || ':' || state || ':' || occurred_at::text, ',' ORDER BY account_id, library_id), '')) FROM libraries.library_change_journal),
  (SELECT string_agg(value, ',' ORDER BY id) FROM catalog.work_titles),
  (SELECT string_agg(printed_title || ':' || format || ':' || page_count, ',' ORDER BY id) FROM catalog.editions),
  (SELECT string_agg(medium || ':' || state || ':' || coalesce(note, '') || ':' || hide_from_public, ',' ORDER BY id) FROM libraries.copies),
  (SELECT string_agg(title_snapshot, ',' ORDER BY id) FROM reading.readings),
  (SELECT string_agg(status || ':' || progress_sequence, ',' ORDER BY id) FROM reading.attempts),
  (SELECT string_agg(unit || ':' || value, ',' ORDER BY id) FROM reading.progress_observations),
  (SELECT string_agg(time_zone_id || ':' || extract(epoch from (ended_at - started_at))::bigint || ':' || coalesce(note, ''), ',' ORDER BY id) FROM reading.sessions),
  (SELECT string_agg(id::text || ':' || sha256 || ':' || state, ',' ORDER BY id) FROM media.cover_objects),
  (SELECT string_agg(library_id::text || ':' || catalog_entry_id::text || ':' || revision, ',' ORDER BY catalog_entry_id) FROM media.book_covers)
);
`;

async function docker(
  arguments_,
  env,
  timeoutMs = PROCESS_TIMEOUT_MS,
  operation = arguments_[0],
) {
  const result = await runBoundedProcess("docker", arguments_, {
    cwd: repositoryRoot,
    env,
    timeoutMs,
  });
  if (result.exitCode !== 0) {
    const error = new DeploymentContractError(
      summarizeProcessResult(operation, result),
    );
    if (operation.startsWith("compose-up-") || operation === "compose-port")
      error.stackDiagnostics = result.stderr;
    throw error;
  }
  return result;
}

function compose(project, env, arguments_) {
  const operation = ["run", "up"].includes(arguments_[0])
    ? `compose-${arguments_[0]}-${arguments_.at(-1)}`
    : `compose-${arguments_[0]}`;
  return docker(
    ["compose", "--project-name", project, ...arguments_],
    env,
    PROCESS_TIMEOUT_MS,
    operation,
  );
}

async function mappedOrigin(project, env, service) {
  const address = (
    await compose(project, env, ["port", service, "8080"])
  ).stdout.trim();
  const match = /^127\.0\.0\.1:([1-9][0-9]{0,4})$/.exec(address);
  if (match === null || Number(match[1]) > 65535) {
    throw new DeploymentContractError(
      "Recovery application did not publish one loopback port.",
    );
  }
  return `http://${address}`;
}

// Test-only mounts keep the production restore-check's ephemeral storage
// contract intact. Only this run's private scratch directory is shared with a
// read-only restored Host so an authenticated HTTP read can prove recovery.
async function writeRecoveryOverride(directory, image, connectionFile, gid) {
  const media = path.join(directory, "restored-media");
  await mkdir(media, { mode: 0o750 });
  await mkdir(path.join(media, "covers"), { mode: 0o750 });
  const file = path.join(directory, "recovery-smoke.json");
  await writeFile(
    file,
    JSON.stringify({
      services: {
        "restore-check": {
          environment: {
            LEGIVUM_RESTORE_MEDIA_ROOT: "/restored-output/covers",
          },
          volumes: [
            {
              type: "bind",
              source: media,
              target: "/restored-output",
              bind: { create_host_path: false },
            },
          ],
        },
        "restored-app": {
          image,
          profiles: ["recovery"],
          restart: "no",
          command: ["Legivum.Host.dll"],
          environment: {
            ConnectionStrings__Database_FILE:
              "/run/secrets/restored_database_connection",
            LEGIVUM_ORIGIN: "http://127.0.0.1:8080",
            Media__CleanupEnabled: "false",
          },
          secrets: ["restored_database_connection"],
          networks: ["recovery-internal", "recovery-http"],
          ports: ["127.0.0.1::8080"],
          read_only: true,
          user: "1654",
          group_add: [gid],
          cap_drop: ["ALL"],
          security_opt: ["no-new-privileges:true"],
          tmpfs: ["/tmp:size=16m,mode=1777"],
          volumes: [
            {
              type: "bind",
              source: media,
              target: "/var/lib/legivum/media",
              read_only: true,
              bind: { create_host_path: false },
            },
            {
              type: "volume",
              source: "data-protection-keys",
              target: "/var/lib/legivum/data-protection-keys",
            },
          ],
          depends_on: { "restore-database": { condition: "service_healthy" } },
          healthcheck: {
            test: ["CMD", "dotnet", "Legivum.Host.dll", "--health-check"],
            interval: "2s",
            timeout: "10s",
            retries: 30,
            start_period: "10s",
          },
        },
      },
      networks: { "recovery-http": {} },
      secrets: { restored_database_connection: { file: connectionFile } },
    }),
    { mode: 0o600 },
  );
  return file;
}

async function runScenario(directory) {
  const uid =
    typeof process.getuid === "function" ? String(process.getuid()) : "1000";
  const gid =
    typeof process.getgid === "function" ? String(process.getgid()) : "1000";
  const entropy = randomBytes(6).toString("hex");
  const project = `legivum-recovery-${entropy}`;
  const image = `legivum:recovery-smoke-${entropy}`;
  const backups = path.join(directory, "backups");
  const passwordFile = path.join(directory, "postgres-password");
  const connectionFile = path.join(directory, "database-connection");
  const restoredConnectionFile = path.join(
    directory,
    "restored-database-connection",
  );
  const registry = createSecretRegistry();
  const password = registry.mint("database-password");
  await mkdir(backups, { mode: 0o700 });
  // Local Compose bind-mounts file-backed secrets into containers running as
  // three different non-root UIDs. The enclosing temp directory is private;
  // the individual files must be readable after the bind mount hides it.
  await writeFile(passwordFile, password, { mode: 0o644 });
  await writeFile(
    connectionFile,
    `Host=database;Port=5432;Database=legivum;Username=legivum;Password=${password}`,
    { mode: 0o644 },
  );
  await writeFile(
    restoredConnectionFile,
    `Host=restore-database;Port=5432;Database=legivum_restore;Username=postgres;Password=${password}`,
    { mode: 0o644 },
  );
  const override = await writeRecoveryOverride(
    directory,
    image,
    restoredConnectionFile,
    gid,
  );
  await Promise.all([
    chmod(backups, 0o700),
    chmod(passwordFile, 0o644),
    chmod(connectionFile, 0o644),
  ]);

  const env = {
    ...process.env,
    COMPOSE_FILE: [path.join(repositoryRoot, "compose.yaml"), override].join(
      path.delimiter,
    ),
    COMPOSE_PROFILES: "",
    ConnectionStrings__Database_FILE: connectionFile,
    LEGIVUM_BACKUP_DIRECTORY: backups,
    LEGIVUM_DB_PASSWORD_FILE: passwordFile,
    LEGIVUM_IMAGE: image,
    LEGIVUM_APP_PORT: "0",
    LEGIVUM_ORIGIN: "http://127.0.0.1:8080",
    LEGIVUM_RECOVERY_GID: gid,
    LEGIVUM_RECOVERY_UID: uid,
  };

  let imageBuilt = false;
  let primaryError;
  try {
    await docker(
      ["build", "--tag", image, "--target", "runtime", "."],
      env,
      BUILD_TIMEOUT_MS,
    );
    imageBuilt = true;
    await compose(project, env, ["up", "--detach", "--wait", "database"]);
    await compose(project, env, ["run", "--rm", "migrate"]);
    await compose(project, env, ["up", "--detach", "--wait", "app"]);
    const sourceOrigin = await mappedOrigin(project, env, "app");
    const setupRun = await compose(
      project,
      { ...env, LEGIVUM_ORIGIN: sourceOrigin },
      ["run", "--rm", "admin", "setup-link"],
    );
    const { credential } = parseSetupLink(setupRun.stdout, {
      origin: sourceOrigin,
    });
    const cover = await createCoverScenario(sourceOrigin, credential, registry);
    await compose(project, env, [
      "exec",
      "--no-TTY",
      "database",
      "psql",
      "--username=legivum",
      "--dbname=legivum",
      "--set=ON_ERROR_STOP=1",
      `--command=${fixtureSql}`,
    ]);
    const sourceFingerprint = (
      await compose(project, env, [
        "exec",
        "--no-TTY",
        "database",
        "psql",
        "--username=legivum",
        "--dbname=legivum",
        "--tuples-only",
        "--no-align",
        `--command=${fingerprintSql}`,
      ])
    ).stdout.trim();
    if (sourceFingerprint.length === 0 || sourceFingerprint.length > 2048) {
      throw new DeploymentContractError(
        "Source recovery fingerprint is invalid.",
      );
    }

    const query = async (sql) =>
      (
        await compose(project, env, [
          "exec",
          "--no-TTY",
          "database",
          "psql",
          "--username=legivum",
          "--dbname=legivum",
          "--no-psqlrc",
          "--tuples-only",
          "--no-align",
          "--set=ON_ERROR_STOP=1",
          `--command=${sql}`,
        ])
      ).stdout.trim();
    const snapshot = { project, env, cwd: repositoryRoot, compose, query };
    const sourceSyncIncarnation = await query(
      "SELECT incarnation FROM libraries.library_sync_stream WHERE singleton",
    );
    const sourceCursor = await readyPull(
      sourceOrigin,
      cover.cookie,
      registry,
      "source-pull",
    );
    const backupResult = await backupWithContention({
      ...snapshot,
      assertWriteBlocked: () => assertCoverWriteBlocked(sourceOrigin, cover),
    });
    const libraryMatch = /^\/api\/v1\/libraries\/([0-9a-f-]{36})\//.exec(
      cover.coverPath,
    );
    if (libraryMatch === null)
      throw new DeploymentContractError(
        "The recovery library fixture is invalid.",
      );
    const fixtureLibrary = libraryMatch[1];
    await query(
      `UPDATE libraries.library_memberships SET role='Editor' WHERE library_id='${fixtureLibrary}'::uuid`,
    );
    const postBackupPage = await pullLibraries(
      sourceOrigin,
      cover.cookie,
      sourceCursor,
    );
    const postBackupCursor = registerPullCursor(
      postBackupPage,
      registry,
      "post-backup-pull",
    );
    if (
      postBackupPage.items.length !== 1 ||
      postBackupPage.items[0].version !== "2" ||
      postBackupPage.hasMore
    )
      throw new DeploymentContractError(
        "The post-backup source cursor did not advance.",
      );
    await assertLostBackupLock({ ...snapshot, backups });
    await assertBackupDeadline({ ...snapshot, backups });
    await assertLostBackupLock({
      ...snapshot,
      backups,
      interrupt: async () => {
        const container = (
          await docker(
            [
              "ps",
              "--quiet",
              "--filter",
              `label=com.docker.compose.project=${project}`,
              "--filter",
              "label=com.docker.compose.service=backup",
            ],
            env,
          )
        ).stdout.trim();
        if (!/^[a-f0-9]{12,64}$/.test(container)) {
          throw new DeploymentContractError(
            "Exactly one owned backup client is required for the interruption test.",
          );
        }
        await docker(["exec", container, "sh", "-c", "killall psql"], env);
      },
    });
    const artifactMatch =
      /^Backup completed: (legivum-backup-[0-9TZ-]+-[0-9a-f]{12})$/mu.exec(
        backupResult.stdout,
      );
    if (artifactMatch === null) {
      throw new DeploymentContractError("Backup artifact identity is invalid.");
    }
    const restoreEnv = {
      ...env,
      COMPOSE_PROFILES: "recovery",
      LEGIVUM_RESTORE_ARTIFACT: `/backups/${artifactMatch[1]}`,
    };
    await compose(project, restoreEnv, ["run", "--rm", "restore-check"]);
    // restore-check writes owner-only files as the host UID. Give only this
    // test Host's supplementary group read access to the private scratch copy;
    // production artifacts and runtime media ownership are unchanged.
    const restoredCovers = path.join(directory, "restored-media", "covers");
    for (const name of await readdir(restoredCovers)) {
      await chmod(path.join(restoredCovers, name), 0o640);
    }

    const restoredFingerprint = (
      await compose(project, restoreEnv, [
        "exec",
        "--no-TTY",
        "restore-database",
        "psql",
        "--username=postgres",
        "--dbname=legivum_restore",
        "--tuples-only",
        "--no-align",
        `--command=${fingerprintSql}`,
      ])
    ).stdout.trim();
    if (restoredFingerprint !== sourceFingerprint) {
      throw new DeploymentContractError(
        "Restored M1 data does not match the source.",
      );
    }

    await compose(project, restoreEnv, [
      "up",
      "--detach",
      "--wait",
      "restored-app",
    ]);
    await assertRestoredCover(
      await mappedOrigin(project, restoreEnv, "restored-app"),
      cover,
      registry,
    );

    const disclosure = await compose(project, restoreEnv, [
      "logs",
      "--no-color",
      "--no-log-prefix",
    ]);
    registry.assertNotDisclosed(
      disclosure.stdout + disclosure.stderr,
      "recovery-logs",
    );

    const queryRestored = async (sql) =>
      (
        await compose(project, restoreEnv, [
          "exec",
          "--no-TTY",
          "restore-database",
          "psql",
          "--username=postgres",
          "--dbname=legivum_restore",
          "--no-psqlrc",
          "--tuples-only",
          "--no-align",
          "--set=ON_ERROR_STOP=1",
          `--command=${sql}`,
        ])
      ).stdout.trim();
    const restoredSyncIncarnation = await queryRestored(
      "SELECT incarnation FROM libraries.library_sync_stream WHERE singleton",
    );
    if (
      !/^[0-9a-f-]{36}$/.test(sourceSyncIncarnation) ||
      !/^[0-9a-f-]{36}$/.test(restoredSyncIncarnation) ||
      restoredSyncIncarnation === sourceSyncIncarnation
    ) {
      throw new DeploymentContractError(
        "Restore did not retire the previous library sync stream.",
      );
    }
    // Reuse the source cursor's version for a different restored membership.
    // The shared key ring still authenticates the old envelope: only the
    // retired stream incarnation can reject this otherwise plausible range.
    await queryRestored(
      `UPDATE libraries.library_memberships SET role='Viewer' WHERE library_id='${fixtureLibrary}'::uuid`,
    );
    const restoredOrigin = await mappedOrigin(
      project,
      restoreEnv,
      "restored-app",
    );
    const stalePull = await pullLibraries(
      restoredOrigin,
      cover.cookie,
      postBackupCursor,
      410,
    );
    if (stalePull.code !== "legivum.sync.cursor_stale")
      throw new DeploymentContractError(
        "The restored application did not reject the retired cursor.",
      );
    await readyPull(restoredOrigin, cover.cookie, registry, "restored-pull", {
      version: "2",
      role: "Viewer",
    });
    const finalDisclosure = await compose(project, restoreEnv, [
      "logs",
      "--no-color",
      "--no-log-prefix",
    ]);
    registry.assertNotDisclosed(
      finalDisclosure.stdout + finalDisclosure.stderr,
      "recovery-pull-logs",
    );
    await assertRestoreGuards({
      project,
      env: restoreEnv,
      cwd: repositoryRoot,
      directory,
      compose,
      queryRestored,
      artifactName: artifactMatch[1],
      fingerprintSql,
    });
  } catch (error) {
    primaryError = error;
    // Only this disposable project's diagnostics are collected. Credentials
    // stay in memory and are removed before a failure log is persisted.
    try {
      const diagnostics = await runBoundedProcess(
        "docker",
        [
          "compose",
          "--project-name",
          project,
          "logs",
          "--no-color",
          "--no-log-prefix",
          "--tail",
          "40",
          "app",
          "restored-app",
          "migrate",
        ],
        { cwd: repositoryRoot, env, timeoutMs: 30_000 },
      );
      let detail = `${safeFailureMessage(error)}\n${error.stackDiagnostics ?? ""}\n${diagnostics.stdout}\n${diagnostics.stderr}`;
      for (const secret of registry.values())
        detail = detail.split(secret).join("[REDACTED]");
      registry.assertNotDisclosed(detail, "recovery-failure");
      await mkdir(path.join(repositoryRoot, "artifacts"), { recursive: true });
      await writeFile(
        path.join(repositoryRoot, "artifacts", "recovery-last-failure.log"),
        detail,
        { mode: 0o600 },
      );
    } catch (diagnosticError) {
      primaryError = combineFailures(primaryError, diagnosticError);
    }
  }

  let cleanupError;
  try {
    await compose(project, env, ["down", "--volumes", "--remove-orphans"]);
    const [containers, networks, volumes] = await Promise.all([
      docker(
        [
          "ps",
          "--all",
          "--quiet",
          "--filter",
          `label=com.docker.compose.project=${project}`,
        ],
        env,
      ),
      docker(
        [
          "network",
          "ls",
          "--quiet",
          "--filter",
          `label=com.docker.compose.project=${project}`,
        ],
        env,
      ),
      docker(
        [
          "volume",
          "ls",
          "--quiet",
          "--filter",
          `label=com.docker.compose.project=${project}`,
        ],
        env,
      ),
    ]);
    if (
      [containers, networks, volumes].some((result) => result.stdout.trim())
    ) {
      throw new DeploymentContractError(
        "Recovery smoke left Docker resources behind.",
      );
    }
    if (imageBuilt) {
      await docker(["image", "rm", "--force", image], env);
    }
  } catch (error) {
    cleanupError = error;
  }
  if (primaryError !== undefined && cleanupError !== undefined) {
    throw combineFailures(primaryError, cleanupError);
  }
  if (primaryError !== undefined) {
    throw primaryError;
  }
  if (cleanupError !== undefined) {
    throw cleanupError;
  }
}

try {
  await withTemporaryDirectory("legivum-recovery-smoke-", runScenario);
  process.stdout.write("Recovery smoke passed.\n");
} catch (error) {
  process.stderr.write(`Recovery smoke failed: ${safeFailureMessage(error)}\n`);
  process.exitCode = 1;
}
