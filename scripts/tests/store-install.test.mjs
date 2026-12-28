import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import {
  chmodSync,
  cpSync,
  existsSync,
  mkdirSync,
  mkdtempSync,
  readdirSync,
  readFileSync,
  rmSync,
  writeFileSync,
} from "node:fs";
import os from "node:os";
import path from "node:path";
import test from "node:test";

const root = path.resolve(import.meta.dirname, "../..");
const read = (name) => readFileSync(path.join(root, name), "utf8");
const compose = read("deploy/store/compose.yaml");
const windows = process.platform === "win32";

function workspace(t) {
  const folder = mkdtempSync(path.join(os.tmpdir(), "legivum-store-"));
  t.after(() => rmSync(folder, { recursive: true, force: true }));
  mkdirSync(path.join(folder, "bin"));
  return folder;
}

function command(folder, name, body) {
  const file = path.join(folder, "bin", name);
  writeFileSync(file, `#!/bin/sh\n${body}\n`);
  chmodSync(file, 0o755);
}

const run = (folder, script, env) =>
  spawnSync("sh", [script], {
    encoding: "utf8",
    timeout: 20_000,
    env: { PATH: `${folder}/bin:${process.env.PATH}`, ...env },
  });

test("the store file is one file with the database image of the backups", () => {
  assert.doesNotMatch(compose, /extends:|env_file:|build:/u);
  const images = [...compose.matchAll(/image: (postgres:\S+)/gu)].map(
    (match) => match[1],
  );
  assert.equal(images.length, 2);
  for (const image of images)
    assert.ok(read("compose.recovery.yaml").includes(`image: ${image}`));
  // The name of an installation made with ./legivum, whose books it would replace.
  assert.match(compose, /^name: legivum-home$/mu);
  // Nobody has to choose a password, and none stands in the file.
  assert.doesNotMatch(compose, /PASSWORD: /u);
});

test("the image carries every tool the first step copies", () => {
  const tools = read("deploy/store/prepare.sh").match(
    /for tool in (.+); do/u,
  )[1];
  const copied = read("Dockerfile").match(
    /COPY --chmod=755[\s\S]+?\.\/store\//u,
  )[0];
  for (const tool of [...tools.split(" "), "prepare.sh"])
    assert.ok(copied.includes(`/${tool}`), tool);
});

test(
  "the first step makes a password once and never replaces a lost one",
  { skip: windows },
  (t) => {
    const folder = workspace(t);
    // Only root may give files away; what is made is what matters here.
    command(folder, "chown", "exit 0");
    const tools = path.join(folder, "tools");
    mkdirSync(tools);
    cpSync(path.join(root, "scripts/recovery"), tools, { recursive: true });
    cpSync(path.join(root, "deploy/store"), tools, { recursive: true });
    const data = path.join(folder, "data");
    mkdirSync(data);
    const env = { LEGIVUM_DATA_ROOT: data, LEGIVUM_TOOLS_SOURCE: tools };
    const script = path.join(root, "deploy/store/prepare.sh");

    const first = run(folder, script, env);
    assert.equal(first.status, 0, first.stderr);
    const file = path.join(data, "system/postgres-password");
    const password = readFileSync(file, "utf8");
    assert.match(password, /^[0-9a-f]{64}$/u);
    assert.ok(!first.stdout.includes(password));
    assert.equal(
      readFileSync(path.join(data, "system/database-connection"), "utf8"),
      `Host=database;Port=5432;Database=legivum;Username=legivum;Password=${password}`,
    );

    writeFileSync(path.join(data, "database/PG_VERSION"), "18");
    assert.equal(run(folder, script, env).status, 0);
    assert.equal(readFileSync(file, "utf8"), password);

    rmSync(file);
    const lost = run(folder, script, env);
    assert.equal(lost.status, 1);
    assert.match(lost.stderr, /password in the folder "system" is gone/u);
    assert.ok(!existsSync(file));
  },
);

test(
  "another version starts only after a backup, and old ones make room",
  { skip: windows },
  (t) => {
    const folder = workspace(t);
    const tools = path.join(folder, "tools");
    const backups = path.join(folder, "backups");
    mkdirSync(tools);
    mkdirSync(backups);
    cpSync(
      path.join(root, "deploy/store/backup-before-update.sh"),
      path.join(tools, "run.sh"),
    );
    writeFileSync(path.join(folder, "password"), "x");
    const update = (version, { started = "t", works = true } = {}) => {
      command(folder, "psql", `echo ${started}`);
      const name = `legivum-backup-202701${version}T000000Z-00000000000a`;
      writeFileSync(
        path.join(tools, "backup.sh"),
        works
          ? `#!/bin/sh\nmkdir "${backups}/${name}" && : > "${backups}/${name}/manifest.txt" && echo "Backup completed: ${name}"\n`
          : "#!/bin/sh\nexit 1\n",
      );
      chmodSync(path.join(tools, "backup.sh"), 0o755);
      return run(folder, path.join(tools, "run.sh"), {
        LEGIVUM_BACKUP_ROOT: backups,
        LEGIVUM_IMAGE_REFERENCE: `legivum:${version}`,
        LEGIVUM_POSTGRES_PASSWORD_FILE: path.join(folder, "password"),
      });
    };
    const saved = () =>
      readdirSync(backups).filter((name) => !name.startsWith("."));

    assert.equal(update("10", { started: "f" }).status, 0);
    assert.deepEqual(saved(), [], "an empty database needs no backup");
    assert.equal(update("11").status, 0);
    assert.equal(
      update("11").status,
      0,
      "the same version saves nothing again",
    );
    assert.equal(saved().length, 1);

    assert.notEqual(update("12", { works: false }).status, 0);
    assert.equal(update("12").status, 0, "it is tried again after a failure");

    const own = "legivum-backup-20200101T000000Z-0123456789ab";
    mkdirSync(path.join(backups, own));
    for (const version of ["13", "14", "15"])
      assert.equal(update(version).status, 0);
    assert.deepEqual(
      saved().map((name) => name.slice(15, 23)),
      ["20200101", "20270113", "20270114", "20270115"],
      "a backup somebody put there stays",
    );
  },
);
