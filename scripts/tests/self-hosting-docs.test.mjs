import assert from "node:assert/strict";
import { execFile } from "node:child_process";
import { access, readFile } from "node:fs/promises";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";
import { promisify } from "node:util";

import { validateManifest } from "../legivum.mjs";

const testDirectory = path.dirname(fileURLToPath(import.meta.url));
const repositoryRoot = path.resolve(testDirectory, "../..");
const execFileAsync = promisify(execFile);

const expectedEnvironment = Object.freeze({
  LEGIVUM_IMAGE: "legivum:0.0.0-local",
  LEGIVUM_APP_PORT: "8080",
  LEGIVUM_ORIGIN: "http://127.0.0.1:8080",
  ConnectionStrings__Database_FILE: "./secrets/database-connection",
  LEGIVUM_DB_PASSWORD_FILE: "./secrets/postgres-password",
  LEGIVUM_BACKUP_DIRECTORY: "./backups",
  LEGIVUM_RECOVERY_UID: "1000",
  LEGIVUM_RECOVERY_GID: "1000",
  LEGIVUM_SYNC_ACCESS_LEASE_DAYS: "30",
  LEGIVUM_SYNC_CURSOR_LIFETIME_DAYS: "30",
  LEGIVUM_SYNC_REMOVED_RETENTION_DAYS: "35",
});

const requiredCommands = Object.freeze([
  "format-check",
  "lint",
  "typecheck",
  "test-fast",
  "test-integration",
  "test-architecture",
  "test-contract",
  "test-e2e",
  "test-migration",
  "test-security",
  "test-deployment",
  "build-production",
]);

async function readRepositoryFile(relativePath) {
  return readFile(path.join(repositoryRoot, relativePath), "utf8");
}

function parseEnvironmentFile(source) {
  const result = {};
  for (const line of source
    .split(/\r?\n/u)
    .map((entry) => entry.trim())
    .filter((entry) => entry.length > 0 && !entry.startsWith("#"))) {
    const separator = line.indexOf("=");
    assert.notEqual(separator, -1, `Invalid environment line: ${line}`);
    const key = line.slice(0, separator);
    assert.equal(
      Object.hasOwn(result, key),
      false,
      `Duplicate environment key: ${key}`,
    );
    result[key] = line.slice(separator + 1);
  }
  return result;
}

async function assertRelativeMarkdownLinksExist(relativeDocumentPath) {
  const source = await readRepositoryFile(relativeDocumentPath);
  const documentDirectory = path.dirname(
    path.join(repositoryRoot, relativeDocumentPath),
  );
  const links = [...source.matchAll(/\[[^\]]+\]\(([^)]+)\)/gu)].map(
    (match) => match[1],
  );

  for (const link of links) {
    if (/^(?:https?:|mailto:|#)/u.test(link)) {
      continue;
    }

    const target = link.split("#", 1)[0];
    assert.ok(
      target.length > 0,
      `Empty relative link in ${relativeDocumentPath}`,
    );
    await access(path.resolve(documentDirectory, target));
  }
}

function phrasePattern(phrase) {
  return new RegExp(
    phrase
      .split(" ")
      .map((part) => part.replace(/[.*+?^${}()|[\]\\]/gu, "\\$&"))
      .join("\\s+"),
    "u",
  );
}

test("self-host environment example has only the supported non-secret keys", async () => {
  const environment = parseEnvironmentFile(
    await readRepositoryFile(".env.example"),
  );

  assert.deepEqual(environment, expectedEnvironment);
  assert.equal(
    Object.values(environment).some((value) =>
      /(?:password=|secret=|token=)/iu.test(value),
    ),
    false,
  );
});

test("self-host credential files are excluded from Git by repository policy", async () => {
  for (const secretPath of [
    "secrets/database-connection",
    "secrets/postgres-password",
  ]) {
    await execFileAsync(
      "git",
      ["check-ignore", "--no-index", "--quiet", secretPath],
      {
        cwd: repositoryRoot,
      },
    );
  }
  await execFileAsync(
    "git",
    ["check-ignore", "--no-index", "--quiet", "backups/example"],
    {
      cwd: repositoryRoot,
    },
  );
});

test("M0-OPS manifest requires the complete gate set without skips", async () => {
  const manifest = JSON.parse(
    await readRepositoryFile(".legivum/verification/M0-OPS-001.json"),
  );

  assert.deepEqual(validateManifest(manifest, "M0-OPS-001"), {
    schemaVersion: 1,
    workItemId: "M0-OPS-001",
    requiredCommands: [...requiredCommands],
    allowSkippedCommands: [],
  });
});

test("public self-host documentation keeps network exposure opt-in and bounded", async () => {
  const guide = await readRepositoryFile("docs/self-hosting.md");

  for (const requiredText of [
    "source-based local evaluation",
    "127.0.0.1",
    "UID 1654",
    "docker compose up --detach --wait",
    "docker compose ps --all",
    "docker compose logs",
    "/health/live",
    "/health/ready",
    "docker compose restart app",
    "docker compose down",
    "docker compose down --volumes",
    "/var/lib/postgresql",
    "External PostgreSQL",
    "compose.external-db.yaml",
    "does not provision",
    "published for both processor types",
    "docker compose run --rm admin setup-link",
    "LEGIVUM_ORIGIN",
    "Data Protection",
    "data-protection-keys",
    "/var/lib/legivum/data-protection-keys",
    "compose.insecure-http.yaml",
    "LEGIVUM_INSECURE_HTTP_BIND",
    "disabled by default",
    "without encryption",
  ]) {
    assert.match(guide, phrasePattern(requiredText));
  }

  assert.match(guide, /literal\s+RFC\s+1918\s+IPv4/iu);
  assert.match(guide, /never\s+bind\s+it\s+to\s+`0\.0\.0\.0`/iu);
  assert.match(guide, /never\s+use[^.]*public[^.]*networks/iu);
  assert.match(guide, /TLS[^.]*reverse\s+proxy|reverse\s+proxy[^.]*TLS/iu);
  assert.match(guide, /permanently\s+deletes[^.]*database/iu);
  assert.match(guide, /version-specific\s+PostgreSQL\s+`18\.4-alpine`/iu);

  // The first-administrator setup flow now exists; the guide must not keep
  // claiming that authentication or bootstrap is unavailable.
  assert.doesNotMatch(
    guide,
    /(?:Authentication|first-admin[a-z]*\s+bootstrap)[^.]*do(?:es)?\s+not\s+exist/iu,
  );

  // Losing the Data Protection key ring invalidates the antiforgery
  // cookies/tokens and future protected payloads — but NOT the authenticated web
  // session, which uses an opaque server-side token bound to its database record,
  // not a Data-Protection-protected cookie. The guide must state this precisely,
  // require a backup of the named volume, and must not overclaim that key loss
  // cryptographically invalidates issued sessions or their cookies.
  assert.match(guide, /key\s+ring/iu);
  assert.match(guide, /antiforgery/iu);
  assert.match(
    guide,
    /(?:lost or deleted|is lost)[^.]*antiforgery[^.]*invalidat/iu,
  );
  assert.match(guide, /opaque[^.]*token/iu);
  assert.match(guide, /not\s+cryptographically\s+invalidat/iu);
  assert.match(guide, /auth\/me/iu);
  // The false overclaim (key loss invalidates every issued session/cookie) must
  // be gone: the session survives key loss.
  assert.doesNotMatch(guide, /every\s+issued\s+session[^.]*invalidat/iu);
  assert.match(guide, /back(?:\s|-)?up[^.]*data-protection-keys/iu);

  // The secret-permission model must be copy/pasteable, work without sudo, and
  // never make the files broadly writable. `umask 077` alone makes the files
  // unreadable by the in-container UID 1654 (it is not the host owner), so the
  // guide must instead use an owner-only secrets directory (mode 0700) holding
  // read-permitted files (mode 0644): the directory keeps other host users out
  // while the mounted files stay readable by the non-root runtime user.
  assert.match(guide, /chmod\s+0?700\s+secrets/iu);
  assert.match(guide, /chmod\s+0?644/iu);
  assert.doesNotMatch(guide, /umask\s+077/u);
});

test("the self-host guide documents the one-shot admin setup workflow", async () => {
  const guide = await readRepositoryFile("docs/self-hosting.md");

  // The exact public command must appear verbatim and produce a setup link.
  assert.match(guide, /docker compose run --rm admin setup-link/u);
  // The admin service is opt-in: it must not start with the stack.
  assert.match(guide, /opt-in|profile/iu);
});

test("the self-host guide documents verified backup without a production restore surface", async () => {
  const guide = await readRepositoryFile("docs/self-hosting.md");
  for (const requiredText of [
    "docker compose run --rm backup",
    "LEGIVUM_RESTORE_ARTIFACT",
    "docker compose run --rm restore-check",
    "restore-database",
    "database.dump",
    "manifest.txt",
    "SHA256SUMS",
    "does not contain",
    "data-protection-keys",
    "never overwrites the running",
    "encrypted",
  ]) {
    assert.match(guide, phrasePattern(requiredText));
  }

  const manifest = JSON.parse(
    await readRepositoryFile(".legivum/verification/M1-BKP-001.json"),
  );
  assert.ok(manifest.requiredCommands.includes("test-recovery"));
  assert.deepEqual(manifest.allowSkippedCommands, []);
});

test("public documents contain no broken relative links", async () => {
  const readme = await readRepositoryFile("README.md");
  assert.match(readme, /\[self-hosting guide\]\(docs\/self-hosting\.md\)/u);

  for (const document of [
    "README.md",
    "CONTRIBUTING.md",
    "SECURITY.md",
    "ROADMAP.md",
    "CHANGELOG.md",
    "docs/self-hosting.md",
    "docs/install.md",
    "docs/home-server.md",
    "docs/releasing.md",
  ]) {
    await assertRelativeMarkdownLinksExist(document);
  }
});
