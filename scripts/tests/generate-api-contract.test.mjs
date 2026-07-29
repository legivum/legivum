import assert from "node:assert/strict";
import { mkdir, mkdtemp, rm, writeFile } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import {
  compareDirectories,
  compareFile,
  parseArguments,
} from "../generate-api-contract.mjs";

test("parseArguments accepts generation and drift-check modes", () => {
  assert.deepEqual(parseArguments([]), { check: false });
  assert.deepEqual(parseArguments(["--check"]), { check: true });
  assert.throws(
    () => parseArguments(["--unknown"]),
    /Usage: generate-api-contract\.mjs \[--check\]/,
  );
});

test("compareFile reports missing and changed generated contracts", async () => {
  const temporaryRoot = await mkdtemp(
    path.join(os.tmpdir(), "legivum-contract-file-test-"),
  );
  const expected = path.join(temporaryRoot, "expected.json");
  const actual = path.join(temporaryRoot, "actual.json");

  try {
    await writeFile(expected, "expected");

    assert.deepEqual(await compareFile(expected, actual, "contract"), [
      "contract is missing.",
    ]);

    await writeFile(actual, "actual");
    assert.deepEqual(await compareFile(expected, actual, "contract"), [
      "contract differs.",
    ]);

    await writeFile(actual, "expected");
    assert.deepEqual(await compareFile(expected, actual, "contract"), []);
  } finally {
    await rm(temporaryRoot, { force: true, recursive: true });
  }
});

test("compareDirectories reports generated client file-list and byte drift", async () => {
  const temporaryRoot = await mkdtemp(
    path.join(os.tmpdir(), "legivum-contract-directory-test-"),
  );
  const expected = path.join(temporaryRoot, "expected");
  const actual = path.join(temporaryRoot, "actual");

  try {
    await Promise.all([
      mkdir(path.join(expected, "nested"), { recursive: true }),
      mkdir(path.join(actual, "nested"), { recursive: true }),
    ]);
    await Promise.all([
      writeFile(path.join(expected, "nested", "schema.d.ts"), "expected"),
      writeFile(path.join(actual, "nested", "schema.d.ts"), "actual"),
      writeFile(path.join(actual, "stale.ts"), "stale"),
    ]);

    assert.deepEqual(await compareDirectories(expected, actual, "client"), [
      "client/nested/schema.d.ts differs.",
      "client/stale.ts is missing from tracked output.",
    ]);

    await Promise.all([
      writeFile(path.join(actual, "nested", "schema.d.ts"), "expected"),
      rm(path.join(actual, "stale.ts")),
    ]);
    assert.deepEqual(await compareDirectories(expected, actual, "client"), []);
  } finally {
    await rm(temporaryRoot, { force: true, recursive: true });
  }
});
