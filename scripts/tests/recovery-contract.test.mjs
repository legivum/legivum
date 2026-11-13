import assert from "node:assert/strict";
import { execFile } from "node:child_process";
import { createHash } from "node:crypto";
import {
  chmod,
  cp,
  lstat,
  mkdir,
  mkdtemp,
  readFile,
  readdir,
  rm,
  symlink,
  writeFile,
} from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";
import { promisify } from "node:util";

const execFileAsync = promisify(execFile);
const testDirectory = path.dirname(fileURLToPath(import.meta.url));
const repositoryRoot = path.resolve(testDirectory, "../..");
const backupScript = path.join(repositoryRoot, "scripts/recovery/backup.sh");
const verifyScript = path.join(
  repositoryRoot,
  "scripts/recovery/verify-artifact.sh",
);
const objectName = "cccccccccccc7ccc8ccccccccccccccc.jpg";
const objectBytes = Buffer.from("Legivum test cover", "utf8");
const objectHash = createHash("sha256").update(objectBytes).digest("hex");

async function executable(filePath, source) {
  await writeFile(filePath, source, { mode: 0o755 });
  await chmod(filePath, 0o755);
}

async function createFixture() {
  const root = await mkdtemp(path.join(os.tmpdir(), "legivum-recovery-test-"));
  const tools = path.join(root, "tools");
  const backups = path.join(root, "backups");
  const media = path.join(root, "media");
  const secret = path.join(root, "database-password");
  await Promise.all([mkdir(tools), mkdir(backups), mkdir(media)]);
  await writeFile(path.join(media, objectName), objectBytes);
  await writeFile(secret, "canary-database-password\n", { mode: 0o600 });

  await executable(
    path.join(tools, "cp"),
    `#!/usr/bin/env sh
set -eu
[ "\${HANG_COPY:-0}" != 1 ] || exec sleep 30
if [ "\${FAIL_COPY:-0}" = 1 ]; then
  printf 'interrupted-copy' > "$3"
  exit 73
fi
command -p cp "$@"
`,
  );

  await executable(
    path.join(tools, "id"),
    `#!/usr/bin/env sh
set -eu
[ "\${1:-}" = -u ]
printf '%s\\n' "\${FAKE_UID:-1000}"
`,
  );
  await executable(
    path.join(tools, "psql"),
    `#!/usr/bin/env sh
set -eu
case "$*" in
  *server_version_num*) [ "\${HANG_PSQL:-0}" != 1 ] || exec sleep 30; printf '180004\\n'; exit ;;
  *MigrationId*) printf '20260824161059_AccessibleBookSearchIndexes\\n'; exit ;;
  *cover_objects*) printf '${objectName} ${objectHash} ${objectBytes.length}\\n'; exit ;;
  *count*) printf '13\\n'; exit ;;
esac
while IFS= read -r statement; do
  case "$statement" in
    *LOCKED:*) printf 'LOCKED:1234\\n' ;;
    *ALIVE:*) printf 'ALIVE:1234:%s\\n' "\${FAKE_LOCK_HELD:-1}" ;;
    *UNLOCKED*) printf 'UNLOCKED\\n' ;;
    *'\\q'*) exit 0 ;;
    *) exit 71 ;;
  esac
done
`,
  );
  await executable(
    path.join(tools, "sha256sum"),
    `#!/usr/bin/env sh
set -eu
if [ -n "\${CHECKSUM_MARKER:-}" ]; then
  : > "$CHECKSUM_MARKER"
  exit 99
fi
command -p sha256sum "$@"
`,
  );
  await executable(
    path.join(tools, "pg_dump"),
    `#!/usr/bin/env sh
set -eu
if [ "\${1:-}" = --version ]; then
  printf 'pg_dump (PostgreSQL) 18.4\\n'
  exit 0
fi
if [ "\${FAIL_PG_DUMP:-0}" = 1 ]; then
  printf 'dump failed without credential disclosure\\n' >&2
  exit 72
fi
for argument do
  case "$argument" in --file=*) target=\${argument#--file=} ;; esac
done
[ -n "\${target:-}" ]
printf 'LEGIVUM-CUSTOM-DUMP\\n' > "$target"
`,
  );
  await executable(
    path.join(tools, "pg_restore"),
    `#!/usr/bin/env sh
set -eu
[ "\${FAIL_PG_RESTORE_LIST:-0}" != 1 ]
[ "\${1:-}" = --list ]
if [ -n "\${RESTORE_MARKER:-}" ]; then : > "$RESTORE_MARKER"; fi
printf 'archive-list\\n'
`,
  );

  return {
    root,
    tools,
    backups,
    secret,
    environment: {
      ...process.env,
      PATH: `${tools}:${process.env.PATH}`,
      LEGIVUM_BACKUP_ROOT: backups,
      LEGIVUM_MEDIA_ROOT: media,
      LEGIVUM_POSTGRES_PASSWORD_FILE: secret,
      LEGIVUM_IMAGE_REFERENCE:
        "ghcr.io/legivum/legivum:0.1.0@sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
      PGHOST: "database",
      PGPORT: "5432",
      PGDATABASE: "legivum",
      PGUSER: "legivum",
    },
  };
}

async function runScript(script, environment, argument) {
  try {
    const result = await execFileAsync(
      script,
      argument === undefined ? [] : [argument],
      { cwd: repositoryRoot, env: environment },
    );
    return { exitCode: 0, ...result };
  } catch (error) {
    return {
      exitCode: error.code,
      stdout: error.stdout ?? "",
      stderr: error.stderr ?? "",
    };
  }
}

async function assertUnsafeChecksumsRejected(fixture, artifact) {
  const checksumFile = path.join(artifact, "SHA256SUMS");
  const original = await readFile(checksumFile, "utf8");
  const marker = path.join(fixture.root, "checksum-invoked");
  for (const row of [
    "unterminated-malformed-row",
    `${"a".repeat(64)}  /dev/zero`,
    `${"a".repeat(64)}  ../outside`,
    `${"a".repeat(64)}  unexpected`,
  ]) {
    await writeFile(checksumFile, original + row);
    const result = await runScript(
      verifyScript,
      { ...fixture.environment, CHECKSUM_MARKER: marker },
      artifact,
    );
    assert.notEqual(result.exitCode, 0);
    assert.equal(result.stderr, "Backup artifact is invalid.\n");
    // Even a syntactically valid infinite device path must be rejected BEFORE
    // invoking the checksum utility; the shim makes this negative bounded.
    await assert.rejects(lstat(marker));
  }
  await writeFile(checksumFile, original);
}

test("backup creates only the verified versioned artifact contract", async (t) => {
  const fixture = await createFixture();
  t.after(() => rm(fixture.root, { recursive: true, force: true }));

  const created = await runScript(backupScript, fixture.environment);
  assert.equal(created.exitCode, 0, created.stderr);
  assert.match(
    created.stdout,
    /^Backup completed: legivum-backup-[0-9TZ-]+-[0-9a-f]{12}\n$/u,
  );
  assert.doesNotMatch(
    created.stdout + created.stderr,
    /canary-database-password/u,
  );
  assert.doesNotMatch(
    created.stdout + created.stderr,
    new RegExp(fixture.root, "u"),
  );

  const entries = await readdir(fixture.backups);
  const artifactMatch = /Backup completed: (legivum-backup-[^\n]+)/u.exec(
    created.stdout,
  );
  assert.ok(artifactMatch);
  const artifactName = artifactMatch[1];
  assert.deepEqual(entries, [artifactName]);
  const artifact = path.join(fixture.backups, artifactName);
  assert.deepEqual((await readdir(artifact)).sort(), [
    "SHA256SUMS",
    "database.dump",
    "manifest.txt",
    "objects",
    "objects.txt",
  ]);
  assert.equal((await lstat(artifact)).mode & 0o777, 0o700);
  assert.equal(
    (await lstat(path.join(artifact, "database.dump"))).mode & 0o777,
    0o600,
  );

  const manifest = await readFile(path.join(artifact, "manifest.txt"), "utf8");
  assert.match(manifest, /^format=legivum-postgresql-media-v2$/mu);
  assert.match(manifest, /^postgres_server_version_num=180004$/mu);
  assert.match(manifest, /^postgres_dump_major=18$/mu);
  assert.match(manifest, /^migration_count=13$/mu);
  assert.match(
    manifest,
    /^latest_migration=20260824161059_AccessibleBookSearchIndexes$/mu,
  );
  assert.doesNotMatch(manifest, /canary-database-password/u);
  assert.doesNotMatch(manifest, new RegExp(fixture.root, "u"));
  assert.match(manifest, /^object_count=1$/mu);
  assert.match(
    manifest,
    new RegExp(`^object_bytes=${objectBytes.length}$`, "mu"),
  );
  assert.deepEqual(await readdir(path.join(artifact, "objects")), [objectName]);

  const verified = await runScript(verifyScript, fixture.environment, artifact);
  assert.equal(verified.exitCode, 0, verified.stderr);
  assert.equal(verified.stdout, "Backup artifact verified.\n");
  await assertUnsafeChecksumsRejected(fixture, artifact);
});

test("failed dump leaves no partial artifact and never echoes the credential", async (t) => {
  const fixture = await createFixture();
  t.after(() => rm(fixture.root, { recursive: true, force: true }));

  const result = await runScript(backupScript, {
    ...fixture.environment,
    FAIL_PG_DUMP: "1",
  });
  assert.notEqual(result.exitCode, 0);
  assert.deepEqual(await readdir(fixture.backups), []);
  assert.doesNotMatch(
    result.stdout + result.stderr,
    /canary-database-password/u,
  );
  assert.doesNotMatch(
    result.stdout + result.stderr,
    new RegExp(fixture.root, "u"),
  );
});

test("backup rejects relative and symlinked output roots", async (t) => {
  const fixture = await createFixture();
  t.after(() => rm(fixture.root, { recursive: true, force: true }));
  const linkedRoot = path.join(fixture.root, "linked-backups");
  await symlink(fixture.backups, linkedRoot);

  for (const root of ["relative", linkedRoot]) {
    const result = await runScript(backupScript, {
      ...fixture.environment,
      LEGIVUM_BACKUP_ROOT: root,
    });
    assert.notEqual(result.exitCode, 0, root);
    assert.equal(result.stderr, "Backup configuration is invalid.\n");
  }
});

test("backup rejects unsafe credential files and root execution", async (t) => {
  const fixture = await createFixture();
  t.after(() => rm(fixture.root, { recursive: true, force: true }));
  const linkedSecret = path.join(fixture.root, "linked-password");
  const multilineSecret = path.join(fixture.root, "multiline-password");
  await Promise.all([
    symlink(fixture.secret, linkedSecret),
    writeFile(multilineSecret, "first\nsecond\n", { mode: 0o600 }),
  ]);

  const cases = [
    { LEGIVUM_POSTGRES_PASSWORD_FILE: "relative-password" },
    { LEGIVUM_POSTGRES_PASSWORD_FILE: linkedSecret },
    { LEGIVUM_POSTGRES_PASSWORD_FILE: multilineSecret },
    { FAKE_UID: "0" },
  ];
  for (const overrides of cases) {
    const result = await runScript(backupScript, {
      ...fixture.environment,
      ...overrides,
    });
    assert.notEqual(result.exitCode, 0, JSON.stringify(overrides));
    assert.equal(result.stderr, "Backup configuration is invalid.\n");
    assert.deepEqual(await readdir(fixture.backups), []);
  }
});

test("verification rejects corruption before pg_restore reads the dump", async (t) => {
  const fixture = await createFixture();
  t.after(() => rm(fixture.root, { recursive: true, force: true }));
  const created = await runScript(backupScript, fixture.environment);
  assert.equal(created.exitCode, 0, created.stderr);
  const artifactMatch = /Backup completed: ([^\n]+)/u.exec(created.stdout);
  assert.ok(artifactMatch);
  const artifactName = artifactMatch[1];
  const artifact = path.join(fixture.backups, artifactName);
  await writeFile(path.join(artifact, "database.dump"), "CORRUPTED\n");
  const marker = path.join(fixture.root, "pg-restore-called");

  const result = await runScript(
    verifyScript,
    { ...fixture.environment, RESTORE_MARKER: marker },
    artifact,
  );
  assert.notEqual(result.exitCode, 0);
  assert.equal(result.stderr, "Backup artifact is invalid.\n");
  await assert.rejects(lstat(marker));
});

test("verification rejects extra entries and symlinks", async (t) => {
  const fixture = await createFixture();
  t.after(() => rm(fixture.root, { recursive: true, force: true }));
  const created = await runScript(backupScript, fixture.environment);
  assert.equal(created.exitCode, 0, created.stderr);
  const artifactMatch = /Backup completed: ([^\n]+)/u.exec(created.stdout);
  assert.ok(artifactMatch);
  const artifactName = artifactMatch[1];
  const artifact = path.join(fixture.backups, artifactName);
  const copy = path.join(fixture.root, "artifact-copy");
  await cp(artifact, copy, { recursive: true });
  await writeFile(path.join(copy, "unexpected"), "nope\n");
  assert.notEqual(
    (await runScript(verifyScript, fixture.environment, copy)).exitCode,
    0,
  );

  await rm(path.join(copy, "unexpected"));
  await rm(path.join(copy, "database.dump"));
  await symlink("manifest.txt", path.join(copy, "database.dump"));
  const linked = await runScript(verifyScript, fixture.environment, copy);
  assert.notEqual(linked.exitCode, 0);
  assert.equal(linked.stderr, "Backup artifact is invalid.\n");
});

test("verification rejects missing, corrupted, extra, and linked cover objects", async (t) => {
  const fixture = await createFixture();
  t.after(() => rm(fixture.root, { recursive: true, force: true }));
  const created = await runScript(backupScript, fixture.environment);
  assert.equal(created.exitCode, 0, created.stderr);
  const name = /Backup completed: ([^\n]+)/u.exec(created.stdout)?.[1];
  assert.ok(name);
  const original = path.join(fixture.backups, name);

  for (const mutation of ["missing", "corrupt", "extra", "symlink"]) {
    const artifact = path.join(fixture.root, `artifact-${mutation}`);
    await cp(original, artifact, { recursive: true });
    const object = path.join(artifact, "objects", objectName);
    if (mutation === "missing" || mutation === "symlink") {
      await rm(object);
    }
    if (mutation === "corrupt") {
      await writeFile(object, "CORRUPTED");
    }
    if (mutation === "extra") {
      await writeFile(path.join(artifact, "objects", "unexpected"), "x");
    }
    if (mutation === "symlink") {
      await symlink(path.join(original, "objects", objectName), object);
    }
    const result = await runScript(verifyScript, fixture.environment, artifact);
    assert.notEqual(result.exitCode, 0, mutation);
    assert.equal(result.stderr, "Backup artifact is invalid.\n", mutation);
  }
});

test("verification rejects signed malformed inventories including a final row without a newline", async (t) => {
  const fixture = await createFixture();
  t.after(() => rm(fixture.root, { recursive: true, force: true }));
  const created = await runScript(backupScript, fixture.environment);
  assert.equal(created.exitCode, 0, created.stderr);
  const name = /Backup completed: ([^\n]+)/u.exec(created.stdout)?.[1];
  assert.ok(name);
  const source = path.join(fixture.backups, name);
  for (const mutation of [
    "path",
    "unsorted",
    "duplicate",
    "unterminated",
    "whitespace",
  ]) {
    const artifact = path.join(fixture.root, `inventory-${mutation}`);
    await cp(source, artifact, { recursive: true });
    let manifest = await readFile(path.join(artifact, "manifest.txt"), "utf8");
    const row = `${objectName} ${objectHash} ${objectBytes.length}`;
    let inventory = `${row}\n`;
    if (mutation === "path")
      inventory = `../outside.jpg ${objectHash} ${objectBytes.length}\n`;
    if (mutation === "unsorted" || mutation === "duplicate") {
      const second =
        mutation === "unsorted"
          ? "dddddddddddd7ddd8ddddddddddddddd.jpg"
          : objectName;
      if (mutation === "unsorted")
        await writeFile(path.join(artifact, "objects", second), objectBytes);
      inventory = `${second} ${objectHash} ${objectBytes.length}\n${row}\n`;
      manifest = manifest
        .replace("object_count=1", "object_count=2")
        .replace(
          `object_bytes=${objectBytes.length}`,
          `object_bytes=${objectBytes.length * 2}`,
        );
    }
    if (mutation === "unterminated" || mutation === "whitespace") {
      await rm(path.join(artifact, "objects", objectName));
      manifest = manifest
        .replace("object_count=1", "object_count=0")
        .replace(`object_bytes=${objectBytes.length}`, "object_bytes=0");
      inventory = mutation === "unterminated" ? "ignored-malformed-row" : " ";
    }
    await writeFile(path.join(artifact, "manifest.txt"), manifest);
    await writeFile(path.join(artifact, "objects.txt"), inventory);
    const checksums = [];
    for (const file of ["database.dump", "manifest.txt", "objects.txt"]) {
      checksums.push(
        `${createHash("sha256")
          .update(await readFile(path.join(artifact, file)))
          .digest("hex")}  ${file}\n`,
      );
    }
    await writeFile(path.join(artifact, "SHA256SUMS"), checksums.join(""));
    const result = await runScript(verifyScript, fixture.environment, artifact);
    assert.notEqual(result.exitCode, 0, mutation);
    assert.equal(result.stderr, "Backup artifact is invalid.\n", mutation);
  }
});

test("backup rejects unavailable media and leaves no artifact", async (t) => {
  const fixture = await createFixture();
  t.after(() => rm(fixture.root, { recursive: true, force: true }));
  await rm(path.join(fixture.environment.LEGIVUM_MEDIA_ROOT, objectName));
  const result = await runScript(backupScript, fixture.environment);
  assert.notEqual(result.exitCode, 0);
  assert.deepEqual(await readdir(fixture.backups), []);
});

test("backup rejects a lost snapshot lock before artifact publication", async (t) => {
  const fixture = await createFixture();
  t.after(() => rm(fixture.root, { recursive: true, force: true }));
  const result = await runScript(backupScript, {
    ...fixture.environment,
    FAKE_LOCK_HELD: "0",
  });
  assert.notEqual(result.exitCode, 0);
  assert.deepEqual(await readdir(fixture.backups), []);
});

test("an interrupted media copy publishes no final or partial backup", async (t) => {
  const fixture = await createFixture();
  t.after(() => rm(fixture.root, { recursive: true, force: true }));
  const result = await runScript(backupScript, {
    ...fixture.environment,
    FAIL_COPY: "1",
  });
  assert.notEqual(result.exitCode, 0);
  assert.deepEqual(await readdir(fixture.backups), []);
});

test("the shared backup deadline interrupts blocked SQL and copy before publication", async (t) => {
  const fixture = await createFixture();
  t.after(() => rm(fixture.root, { recursive: true, force: true }));
  for (const stage of ["HANG_PSQL", "HANG_COPY"]) {
    const started = performance.now();
    const result = await runScript(backupScript, {
      ...fixture.environment,
      LEGIVUM_BACKUP_TIMEOUT_SECONDS: "2",
      [stage]: "1",
    });
    assert.notEqual(result.exitCode, 0, stage);
    assert.ok(performance.now() - started < 8000, stage);
    assert.deepEqual(await readdir(fixture.backups), []);
    assert.doesNotMatch(
      result.stdout + result.stderr,
      /canary-database-password/u,
    );
  }
});

test("backup rejects zero, ambiguous, oversized and nonnumeric duration budgets", async (t) => {
  const fixture = await createFixture();
  t.after(() => rm(fixture.root, { recursive: true, force: true }));
  for (const budget of [
    "0",
    "0600",
    "008",
    "601",
    "99999999999999999",
    "-1",
    "invalid",
  ]) {
    const result = await runScript(backupScript, {
      ...fixture.environment,
      LEGIVUM_BACKUP_TIMEOUT_SECONDS: budget,
    });
    assert.notEqual(result.exitCode, 0);
    assert.equal(result.stderr, "Backup configuration is invalid.\n");
    assert.deepEqual(await readdir(fixture.backups), []);
  }
});

test("historical database-only v1 artifacts remain verifiable", async (t) => {
  const fixture = await createFixture();
  t.after(() => rm(fixture.root, { recursive: true, force: true }));
  const created = await runScript(backupScript, fixture.environment);
  assert.equal(created.exitCode, 0, created.stderr);
  const name = /Backup completed: ([^\n]+)/u.exec(created.stdout)?.[1];
  assert.ok(name);
  const source = path.join(fixture.backups, name);
  const legacy = path.join(fixture.root, "legacy-v1");
  await mkdir(legacy);
  const dump = await readFile(path.join(source, "database.dump"));
  const sourceManifest = await readFile(
    path.join(source, "manifest.txt"),
    "utf8",
  );
  const lines = sourceManifest.trimEnd().split("\n").slice(0, 7);
  lines[0] = "format=legivum-postgresql-custom-v1";
  const manifest = `${lines.join("\n")}\n`;
  await writeFile(path.join(legacy, "database.dump"), dump);
  await writeFile(path.join(legacy, "manifest.txt"), manifest);
  await writeFile(
    path.join(legacy, "SHA256SUMS"),
    `${createHash("sha256").update(dump).digest("hex")}  database.dump\n${createHash("sha256").update(manifest).digest("hex")}  manifest.txt\n`,
  );
  const verified = await runScript(verifyScript, fixture.environment, legacy);
  assert.equal(verified.exitCode, 0, verified.stderr);
  await assertUnsafeChecksumsRejected(fixture, legacy);
});
