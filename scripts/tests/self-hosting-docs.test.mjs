import assert from "node:assert/strict";
import { access, readFile } from "node:fs/promises";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";

import { validateManifest } from "../legivum.mjs";

const testDirectory = path.dirname(fileURLToPath(import.meta.url));
const repositoryRoot = path.resolve(testDirectory, "../..");

const expectedEnvironment = Object.freeze({
  LEGIVUM_IMAGE: "legivum:0.0.0-local",
  LEGIVUM_APP_PORT: "8080",
  ConnectionStrings__Database_FILE: "./secrets/database-connection",
  LEGIVUM_DB_PASSWORD_FILE: "./secrets/postgres-password",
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

test("public self-host documentation keeps the M0 safety boundary explicit", async () => {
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
    "Multi-architecture publishing is deferred",
  ]) {
    assert.match(guide, phrasePattern(requiredText));
  }

  assert.match(
    guide,
    /does\s+not\s+support\s+LAN\s+or\s+public\s+Internet\s+exposure/iu,
  );
  assert.match(guide, /TLS[^.]*reverse\s+proxy|reverse\s+proxy[^.]*TLS/iu);
  assert.match(guide, /permanently\s+deletes[^.]*database/iu);
  assert.match(guide, /version-specific\s+PostgreSQL\s+`18\.4-alpine`/iu);
});

test("README and self-host guide contain no broken relative links", async () => {
  const readme = await readRepositoryFile("README.md");
  assert.match(readme, /\[self-hosting guide\]\(docs\/self-hosting\.md\)/u);

  await assertRelativeMarkdownLinksExist("README.md");
  await assertRelativeMarkdownLinksExist("docs/self-hosting.md");
});
