import { createHash, randomBytes } from "node:crypto";
import { chmod, mkdir, writeFile } from "node:fs/promises";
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

const repositoryRoot = path.resolve(
  path.dirname(fileURLToPath(import.meta.url)),
  "../..",
);
const PROCESS_TIMEOUT_MS = 3 * 60 * 1000;
const BUILD_TIMEOUT_MS = 15 * 60 * 1000;
const coverObjectId = "cccccccc-cccc-7ccc-8ccc-cccccccccccc";
const coverObjectName = `${coverObjectId.replaceAll("-", "")}.jpg`;
const coverBytes = Buffer.from("Legivum recovery cover fixture", "utf8");
const coverHash = createHash("sha256").update(coverBytes).digest("hex");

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
INSERT INTO media.cover_objects
  (id, sha256, bytes, input_bytes, width, height, state, created_at)
VALUES ('${coverObjectId}', '${coverHash}', ${coverBytes.length}, ${coverBytes.length},
  1, 1, 'Ready', '2026-08-26T10:41:00Z');
INSERT INTO media.book_covers (library_id, catalog_entry_id, revision, object_id)
VALUES ('33333333-3333-7333-8333-333333333333',
  '66666666-6666-7666-8666-666666666666', 1, '${coverObjectId}');
`;

const fingerprintSql = `
SELECT concat_ws('|',
  (SELECT count(*) FROM operations."__EFMigrationsHistory"),
  (SELECT string_agg(username || ':' || status, ',' ORDER BY username) FROM identity.accounts WHERE username LIKE 'Recovery%'),
  (SELECT string_agg(name || ':' || coalesce(description, '') || ':' || is_visible_on_profile, ',' ORDER BY id) FROM libraries.libraries),
  (SELECT string_agg(role, ',' ORDER BY role) FROM libraries.library_memberships),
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
    throw new DeploymentContractError(
      summarizeProcessResult(operation, result),
    );
  }
  return result;
}

function compose(project, env, arguments_) {
  const operation =
    arguments_[0] === "run"
      ? `compose-run-${arguments_.at(-1)}`
      : `compose-${arguments_[0]}`;
  return docker(
    ["compose", "--project-name", project, ...arguments_],
    env,
    PROCESS_TIMEOUT_MS,
    operation,
  );
}

async function runScenario(directory) {
  const entropy = randomBytes(6).toString("hex");
  const project = `legivum-recovery-${entropy}`;
  const image = `legivum:recovery-smoke-${entropy}`;
  const backups = path.join(directory, "backups");
  const passwordFile = path.join(directory, "postgres-password");
  const connectionFile = path.join(directory, "database-connection");
  const password = `recovery-${randomBytes(18).toString("base64url")}`;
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
  await Promise.all([
    chmod(backups, 0o700),
    chmod(passwordFile, 0o644),
    chmod(connectionFile, 0o644),
  ]);

  const uid =
    typeof process.getuid === "function" ? String(process.getuid()) : "1000";
  const gid =
    typeof process.getgid === "function" ? String(process.getgid()) : "1000";
  const env = {
    ...process.env,
    ConnectionStrings__Database_FILE: connectionFile,
    LEGIVUM_BACKUP_DIRECTORY: backups,
    LEGIVUM_DB_PASSWORD_FILE: passwordFile,
    LEGIVUM_IMAGE: image,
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
    await compose(project, env, [
      "run",
      "--rm",
      "--no-deps",
      "--entrypoint",
      "sh",
      "app",
      "-c",
      `printf '%s' '${coverBytes.toString("utf8").trimEnd()}' > /var/lib/legivum/media/covers/${coverObjectName}`,
    ]);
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

    const backupResult = await compose(project, env, ["run", "--rm", "backup"]);
    const artifactMatch =
      /^Backup completed: (legivum-backup-[0-9TZ-]+-[0-9a-f]{12})$/mu.exec(
        backupResult.stdout,
      );
    if (artifactMatch === null) {
      throw new DeploymentContractError("Backup artifact identity is invalid.");
    }
    const restoreEnv = {
      ...env,
      LEGIVUM_RESTORE_ARTIFACT: `/backups/${artifactMatch[1]}`,
    };
    await compose(project, restoreEnv, ["run", "--rm", "restore-check"]);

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

    const repeated = await runBoundedProcess(
      "docker",
      [
        "compose",
        "--project-name",
        project,
        "run",
        "--rm",
        "--no-deps",
        "restore-check",
      ],
      { cwd: repositoryRoot, env: restoreEnv, timeoutMs: PROCESS_TIMEOUT_MS },
    );
    if (repeated.exitCode === 0) {
      throw new DeploymentContractError(
        "Restore check accepted a non-empty target database.",
      );
    }
  } catch (error) {
    primaryError = error;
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
