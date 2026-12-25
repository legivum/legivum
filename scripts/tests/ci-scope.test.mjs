import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { mkdir, mkdtemp, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import path from "node:path";
import test from "node:test";

import {
  affectsServer,
  isServerPath,
  readPullRequestDiff,
} from "../ci-scope.mjs";

const webPaths = [
  "apps/web/android/app/src/main/res/values/strings.xml",
  "apps/web/brand/legivum-mark.svg",
  "apps/web/e2e/ui.ts",
  "apps/web/public/favicon.svg",
  "apps/web/scripts/pwa/validatePwaBuild.ts",
  "apps/web/src/app/styles.css",
  "docs/ui-guidelines.md",
];

test("only listed web and documentation paths leave the server gates out", () => {
  for (const file of webPaths) {
    assert.equal(isServerPath(file), false, file);
  }
  for (const file of [
    ".github/workflows/ci.yml",
    "Dockerfile",
    "apps/web/index.html",
    "apps/web/package.json",
    "apps/web/src/shared/api/generated/schema.d.ts",
    "apps/web/srcfile.ts",
    "apps/web/vite.config.ts",
    "apps/new/file.ts",
    "compose.yaml",
    "contracts/openapi/v1.json",
    "package.json",
    "pnpm-lock.yaml",
    "scripts/ci-scope.mjs",
    "src/Legivum.Host/Program.cs",
    "tests/Legivum.Api.IntegrationTests/Any.cs",
  ]) {
    assert.equal(isServerPath(file), true, file);
  }
});

test("one server path, an unknown change or another event runs every gate", () => {
  const eventName = "pull_request";
  assert.equal(affectsServer({ eventName, diff: webPaths }), false);
  assert.equal(
    affectsServer({ eventName, diff: [...webPaths, "Dockerfile"] }),
    true,
  );
  assert.equal(affectsServer({ eventName, diff: null }), true);
  assert.equal(affectsServer({ eventName, diff: [] }), true);
  for (const other of ["merge_group", "push", ""]) {
    assert.equal(affectsServer({ eventName: other, diff: webPaths }), true);
  }
});

test("the change is read from the pull request merge commit", async () => {
  const root = await mkdtemp(path.join(tmpdir(), "legivum-ci-scope-"));
  const git = (arguments_) => {
    const result = spawnSync(
      "git",
      [
        "-c",
        "user.name=Legivum Tests",
        "-c",
        "user.email=tests@example.invalid",
        ...arguments_,
      ],
      { cwd: root, encoding: "utf8" },
    );
    return { code: result.status, output: result.stdout.trim() };
  };
  const run = (...arguments_) => assert.equal(git(arguments_).code, 0);
  const write = async (file, text) => {
    await mkdir(path.dirname(path.join(root, file)), { recursive: true });
    await writeFile(path.join(root, file), text);
    run("add", "--all");
    run("commit", "--quiet", `--message=${file}`);
  };
  try {
    run("init", "--quiet", "--initial-branch=main");
    await write("src/Moved.cs", "a file long enough to be seen as a rename\n");
    assert.equal(await readPullRequestDiff(git), null);

    run("checkout", "--quiet", "-b", "web");
    await write("apps/web/src/ş ü.ts", "web\n");
    run("checkout", "--quiet", "-b", "move");
    await mkdir(path.join(root, "docs"));
    run("mv", "src/Moved.cs", "docs/Moved.cs");
    run("commit", "--quiet", "--message=move");

    // main moves on with a server change the pull request did not make.
    run("checkout", "--quiet", "main");
    await write("compose.yaml", "server\n");
    run("checkout", "--quiet", "--detach");
    run("merge", "--quiet", "--no-ff", "-m", "merge", "web");
    assert.deepEqual(await readPullRequestDiff(git), ["apps/web/src/ş ü.ts"]);

    run("checkout", "--quiet", "--detach", "main");
    run("merge", "--quiet", "--no-ff", "-m", "merge", "move");
    assert.deepEqual(await readPullRequestDiff(git), [
      "apps/web/src/ş ü.ts",
      "docs/Moved.cs",
      "src/Moved.cs",
    ]);
  } finally {
    await rm(root, { recursive: true, force: true });
  }
});
