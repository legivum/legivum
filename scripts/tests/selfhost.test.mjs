import assert from "node:assert/strict";
import { execFile } from "node:child_process";
import {
  chmod,
  mkdir,
  mkdtemp,
  readFile,
  readdir,
  rm,
  stat,
  writeFile,
} from "node:fs/promises";
import { tmpdir } from "node:os";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";

const root = path.resolve(
  path.dirname(fileURLToPath(import.meta.url)),
  "../..",
);

function run(command, arguments_, options) {
  return new Promise((resolve) => {
    execFile(command, arguments_, options, (error, stdout, stderr) => {
      resolve({ code: error?.code ?? 0, stdout, stderr });
    });
  });
}

// Stands in for Docker: writes down what it was asked and starts nothing.
const fakeDocker = `#!/bin/sh
printf '%s\\n' "$*" >> "$FAKE_LOG"
case "$*" in
  "volume inspect "*) [ -n "\${FAKE_VOLUME:-}" ] && [ "$3" = "$FAKE_VOLUME" ] ;;
  *"admin setup-link") echo "http://127.0.0.1/setup#token=example" ;;
  *) exit 0 ;;
esac
`;

async function installation(context) {
  const work = await mkdtemp(path.join(tmpdir(), "legivum-selfhost-"));
  context.after(() => rm(work, { recursive: true, force: true }));
  const packed = await run(path.join(root, "scripts/release/bundle.sh"), [
    "1.2.3",
    path.join(work, "release"),
  ]);
  assert.equal(packed.code, 0, packed.stderr);
  const unpacked = await run("tar", [
    "-xzf",
    path.join(work, "release/legivum-selfhost.tar.gz"),
    "-C",
    work,
  ]);
  assert.equal(unpacked.code, 0, unpacked.stderr);
  await mkdir(path.join(work, "bin"));
  await writeFile(path.join(work, "bin/docker"), fakeDocker);
  await chmod(path.join(work, "bin/docker"), 0o755);
  const log = path.join(work, "docker.log");
  await writeFile(log, "");
  const folder = path.join(work, "legivum");
  return {
    work,
    folder,
    legivum: (arguments_, environment = {}) =>
      run(path.join(folder, "legivum"), arguments_, {
        env: {
          PATH: `${path.join(work, "bin")}:${process.env.PATH}`,
          FAKE_LOG: log,
          ...environment,
        },
      }),
    asked: async () => (await readFile(log, "utf8")).split("\n"),
    settings: async () =>
      Object.fromEntries(
        (await readFile(path.join(folder, ".env"), "utf8"))
          .split("\n")
          .filter((line) => line !== "" && !line.startsWith("#"))
          .map((line) => [
            line.slice(0, line.indexOf("=")),
            line.slice(line.indexOf("=") + 1),
          ]),
      ),
  };
}

test("setup makes its own passwords, keeps them, and starts the released image", async (context) => {
  const { folder, legivum, settings, asked } = await installation(context);
  const first = await legivum(["setup", "--local", "--port", "8123"]);
  assert.equal(first.code, 0, first.stderr);
  assert.match(first.stdout, /http:\/\/127\.0\.0\.1:8123/u);
  assert.match(first.stdout, /setup#token=example/u);

  const password = path.join(folder, "secrets/postgres-password");
  const secret = (await readFile(password, "utf8")).trim();
  assert.match(secret, /^[0-9a-f]{64}$/u);
  assert.ok(
    (
      await readFile(path.join(folder, "secrets/database-connection"), "utf8")
    ).endsWith(`Password=${secret}`),
  );
  // The folder keeps others out; the containers' user reads the files.
  assert.equal((await stat(path.dirname(password))).mode & 0o777, 0o700);
  assert.equal((await stat(password)).mode & 0o777, 0o644);
  assert.equal((await settings()).LEGIVUM_IMAGE, "ghcr.io/legivum/legivum:1.2.3");
  assert.doesNotMatch((await asked()).join("\n"), new RegExp(secret, "u"));
  assert.doesNotMatch(first.stdout + first.stderr, new RegExp(secret, "u"));

  // Changing how it is opened keeps the password and other settings.
  await writeFile(
    path.join(folder, ".env"),
    `${await readFile(path.join(folder, ".env"), "utf8")}# mine\nLEGIVUM_LIBRARY_CATALOG_PORT=2100\n`,
  );
  const second = await legivum(["setup", "--domain", "books.example.org"]);
  assert.equal(second.code, 0, second.stderr);
  assert.equal((await readFile(password, "utf8")).trim(), secret);
  const changed = await settings();
  assert.equal(changed.LEGIVUM_ORIGIN, "https://books.example.org");
  assert.equal(changed.LEGIVUM_LIBRARY_CATALOG_PORT, "2100");
  assert.match(await readFile(path.join(folder, ".env"), "utf8"), /# mine/u);
  assert.ok(
    (await asked()).some(
      (line) => line.includes("compose.https.yaml") && line.includes(" up "),
    ),
  );
});

test("setup leaves another folder's Legivum alone", async (context) => {
  const { folder, legivum, asked } = await installation(context);
  const refused = await legivum(["setup", "--local"], {
    FAKE_VOLUME: "legivum_database-data",
  });
  assert.equal(refused.code, 1);
  assert.match(refused.stderr, /already has a Legivum/u);
  assert.ok(!(await asked()).some((line) => line.includes(" up ")));
  assert.ok(!(await readdir(folder)).includes("secrets"));

  const other = await legivum(["setup", "--local"], {
    FAKE_VOLUME: "legivum_database-data",
    LEGIVUM_PROJECT: "legivum2",
  });
  assert.equal(other.code, 0, other.stderr);
  assert.ok((await asked()).some((line) => line.includes("-p legivum2 ")));
});

test("setup refuses addresses that would not work or not be private", async (context) => {
  const { legivum, asked } = await installation(context);
  for (const options of [
    ["--lan", "8.8.8.8"],
    ["--lan", "0.0.0.0"],
    ["--lan", "172.32.0.1"],
    ["--domain", "books"],
    ["--domain", "a..b"],
    ["--domain", "x.org}\nmalicious"],
    ["--origin", "http://books.example.org"],
    ["--origin", "https://books.example.org/path"],
    ["--local", "--port", "0"],
    ["--local", "--port", "8080;id"],
    ["--unknown"],
  ]) {
    const result = await legivum(["setup", ...options]);
    assert.equal(result.code, 1, options.join(" "));
  }
  assert.ok(!(await asked()).some((line) => line.includes(" up ")));
});

test("restore takes only a backup from the backups folder, and asks first", async (context) => {
  const { folder, legivum, asked } = await installation(context);
  assert.equal((await legivum(["setup", "--local"])).code, 0);
  const before = (await asked()).length;
  for (const name of ["", "../secrets", "legivum-backup-missing", "/etc"]) {
    assert.equal((await legivum(["restore", name, "--yes"])).code, 1);
  }
  const name = "legivum-backup-20260101T000000Z-0123456789ab";
  await mkdir(path.join(folder, "backups", name));
  const unasked = await legivum(["restore", name]);
  assert.equal(unasked.code, 1);
  assert.match(unasked.stderr, /--yes/u);
  assert.equal((await asked()).length, before);
});

test("the bundle's compose file stands alone and keeps the start order", async (context) => {
  const { folder } = await installation(context);
  const files = await readdir(folder);
  assert.deepEqual(
    files.filter((name) => name.startsWith("compose.")).sort(),
    ["compose.https.yaml", "compose.insecure-http.yaml", "compose.yaml"],
  );
  const compose = await readFile(path.join(folder, "compose.yaml"), "utf8");
  // Old versions of Docker Compose drop every depends_on of such a file.
  assert.doesNotMatch(compose, /extends/u);
  const app = compose.slice(compose.indexOf("\n  app:"));
  assert.match(
    app.slice(0, app.indexOf("environment:")),
    /migrate:\s+condition: service_completed_successfully/u,
  );
  // Nothing of this computer, and no secret, is written into it.
  assert.ok(!compose.includes(root));
  assert.match(compose, /image: \$\{LEGIVUM_IMAGE:/u);
});

test("a bundle is the same every time and says its version", async (context) => {
  const { work, folder } = await installation(context);
  const again = await run(path.join(root, "scripts/release/bundle.sh"), [
    "1.2.3",
    path.join(work, "again"),
  ]);
  assert.equal(again.code, 0, again.stderr);
  assert.equal(
    await readFile(path.join(work, "release/SHA256SUMS"), "utf8"),
    await readFile(path.join(work, "again/SHA256SUMS"), "utf8"),
  );
  assert.equal(await readFile(path.join(folder, "VERSION"), "utf8"), "1.2.3\n");
  for (const version of ["v1.2.3", "1.2", "latest", "1.2.3;id"]) {
    const refused = await run(path.join(root, "scripts/release/bundle.sh"), [
      version,
      path.join(work, "no"),
    ]);
    assert.equal(refused.code, 2, version);
  }
});
