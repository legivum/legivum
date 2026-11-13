import { createHash } from "node:crypto";
import {
  copyFile,
  mkdir,
  readFile,
  readdir,
  rm,
  writeFile,
} from "node:fs/promises";
import path from "node:path";

import {
  DeploymentContractError,
  runBoundedProcess,
} from "../deployment/contract.mjs";

async function writeLegacyManifest(directory, sourceManifest) {
  const lines = sourceManifest.trimEnd().split("\n").slice(0, 7);
  lines[0] = "format=legivum-postgresql-custom-v1";
  const manifest = `${lines.join("\n")}\n`;
  const dump = await readFile(path.join(directory, "database.dump"));
  await writeFile(path.join(directory, "manifest.txt"), manifest, {
    mode: 0o600,
  });
  await writeFile(
    path.join(directory, "SHA256SUMS"),
    `${createHash("sha256").update(dump).digest("hex")}  database.dump\n${createHash("sha256").update(manifest).digest("hex")}  manifest.txt\n`,
    { mode: 0o600 },
  );
}

export async function assertRestoreGuards({
  project,
  env,
  cwd,
  directory,
  compose,
  queryRestored,
  artifactName,
  fingerprintSql,
}) {
  const run = (args) =>
    runBoundedProcess(
      "docker",
      ["compose", "--project-name", project, ...args],
      { cwd, env, timeoutMs: 3 * 60 * 1000 },
    );
  const expectFailure = async (args, message) => {
    const result = await run(args);
    if (result.exitCode === 0 || !result.stderr.includes(message)) {
      throw new DeploymentContractError(
        "A restore guard did not reject its intended failure condition.",
      );
    }
  };
  const resetDatabase = async () => {
    await compose(project, env, [
      "rm",
      "--force",
      "--stop",
      "restore-database",
    ]);
    await compose(project, env, [
      "up",
      "--detach",
      "--wait",
      "restore-database",
    ]);
  };
  const media = path.join(directory, "restored-media", "covers");
  if ((await readdir(media)).length === 0)
    throw new DeploymentContractError(
      "The restored-media guard fixture is empty.",
    );

  await compose(project, env, ["stop", "restored-app"]);
  // Supply an empty media destination so a non-empty database is tested
  // independently of the media guard that otherwise runs first.
  await expectFailure(
    [
      "run",
      "--rm",
      "--no-deps",
      "--entrypoint",
      "sh",
      "restore-check",
      "-c",
      'mkdir /tmp/empty-media && export LEGIVUM_RESTORE_MEDIA_ROOT=/tmp/empty-media && exec /opt/legivum/recovery/restore-check.sh "$1"',
      "restore-guard",
      `/backups/${artifactName}`,
    ],
    "Restore check failed.",
  );

  await resetDatabase();
  await expectFailure(
    ["run", "--rm", "--no-deps", "restore-check"],
    "Restore check configuration is invalid.",
  );
  if (
    (await queryRestored(
      "SELECT to_regclass('operations.\"__EFMigrationsHistory\"') IS NULL",
    )) !== "t"
  ) {
    throw new DeploymentContractError(
      "A rejected media destination changed the empty restore database.",
    );
  }
  // This path is generated under the private disposable scenario directory;
  // no operator media directory or persistent application volume is removed.
  await rm(media, { recursive: true });
  await mkdir(media, { mode: 0o750 });

  const backups = path.join(directory, "backups");
  const source = path.join(backups, artifactName);
  const sourceManifest = await readFile(
    path.join(source, "manifest.txt"),
    "utf8",
  );
  const legacyWithMedia = path.join(backups, "legacy-with-media");
  await mkdir(legacyWithMedia, { mode: 0o700 });
  await copyFile(
    path.join(source, "database.dump"),
    path.join(legacyWithMedia, "database.dump"),
  );
  await writeLegacyManifest(legacyWithMedia, sourceManifest);
  await expectFailure(
    ["run", "--rm", "--no-deps", "restore-check", "/backups/legacy-with-media"],
    "Restore check failed.",
  );
  if (
    (await queryRestored("SELECT count(*) FROM media.cover_objects")) !== "1"
  ) {
    throw new DeploymentContractError(
      "The database-only rejection did not exercise a dump containing private media.",
    );
  }

  // A genuine PostgreSQL custom archive with no media rows exercises v1
  // compatibility, rather than a fake pg_restore/list success.
  await queryRestored(
    "BEGIN; DELETE FROM media.cover_operations; DELETE FROM media.book_covers; DELETE FROM media.cover_objects; COMMIT;",
  );
  const expected = await queryRestored(fingerprintSql);
  const legacyWithoutMedia = path.join(backups, "legacy-without-media");
  await mkdir(legacyWithoutMedia, { mode: 0o700 });
  await compose(project, env, [
    "run",
    "--rm",
    "--no-deps",
    "--volume",
    `${legacyWithoutMedia}:/legacy`,
    "--entrypoint",
    "sh",
    "restore-check",
    "-c",
    'export PGPASSWORD="$(cat "$LEGIVUM_POSTGRES_PASSWORD_FILE")"; exec pg_dump --format=custom --no-owner --no-privileges --file=/legacy/database.dump',
  ]);
  await writeLegacyManifest(legacyWithoutMedia, sourceManifest);
  await resetDatabase();
  await compose(project, env, [
    "run",
    "--rm",
    "--no-deps",
    "restore-check",
    "/backups/legacy-without-media",
  ]);
  if ((await queryRestored(fingerprintSql)) !== expected) {
    throw new DeploymentContractError(
      "The v1 no-media restore changed its database fingerprint.",
    );
  }
}
