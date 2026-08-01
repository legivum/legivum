import assert from "node:assert/strict";
import test from "node:test";

import { DeploymentContractError } from "../deployment/contract.mjs";
import {
  HOST_ENTRYPOINT,
  MIGRATOR_ENTRYPOINT,
  RUNTIME_TARGET,
  assertHostIsDefaultEntrypoint,
  assertImageLicenseLabel,
  assertLicenseBundle,
  assertNoBuildTooling,
  assertRunsAsNonRoot,
  createImageBuildArguments,
  evaluateHttpSmoke,
  parseImageInspection,
} from "../deployment/image.mjs";

test("image build arguments target the runtime stage with a safe tag", () => {
  const args = createImageBuildArguments({
    contextPath: ".",
    tag: "legivum-smoke:run",
  });
  assert.deepEqual(args, [
    "build",
    "--target",
    RUNTIME_TARGET,
    "--tag",
    "legivum-smoke:run",
    "--file",
    "Dockerfile",
    ".",
  ]);

  assert.throws(
    () => createImageBuildArguments({ contextPath: ".", tag: "../evil" }),
    DeploymentContractError,
  );
  assert.throws(
    () => createImageBuildArguments({ contextPath: "", tag: "ok" }),
    DeploymentContractError,
  );
});

test("image inspection parsing extracts config and rejects malformed input", () => {
  const parsed = parseImageInspection(
    JSON.stringify([
      {
        Architecture: "amd64",
        Config: {
          User: "64198:64198",
          Entrypoint: ["dotnet"],
          Cmd: [HOST_ENTRYPOINT],
          Labels: { "org.opencontainers.image.title": "Legivum" },
        },
      },
    ]),
  );
  assert.equal(parsed.user, "64198:64198");
  assert.deepEqual(parsed.command, [HOST_ENTRYPOINT]);
  assert.equal(parsed.architecture, "amd64");
  assert.equal(parsed.labels["org.opencontainers.image.title"], "Legivum");

  assert.throws(
    () => parseImageInspection("not json"),
    DeploymentContractError,
  );
  assert.throws(
    () => parseImageInspection(JSON.stringify([])),
    DeploymentContractError,
  );
});

test("non-root assertion rejects root by name, id and prefixes", () => {
  assert.equal(assertRunsAsNonRoot("64198:64198"), "64198:64198");
  for (const user of ["", "0", "root", "0:0", "root:root"]) {
    assert.throws(() => assertRunsAsNonRoot(user), DeploymentContractError);
  }
});

test("default invocation must start Host and never the Migrator", () => {
  assert.deepEqual(
    assertHostIsDefaultEntrypoint({
      entrypoint: ["dotnet"],
      command: [HOST_ENTRYPOINT],
    }),
    ["dotnet", HOST_ENTRYPOINT],
  );
  assert.throws(
    () =>
      assertHostIsDefaultEntrypoint({
        entrypoint: ["dotnet"],
        command: [MIGRATOR_ENTRYPOINT],
      }),
    DeploymentContractError,
  );
  assert.throws(
    () =>
      assertHostIsDefaultEntrypoint({ entrypoint: ["dotnet"], command: [] }),
    DeploymentContractError,
  );
});

test("runtime listing must not contain build tooling", () => {
  assert.equal(
    assertNoBuildTooling("/usr/bin/dotnet\n/app/Legivum.Host.dll\n"),
    true,
  );
  assert.throws(
    () => assertNoBuildTooling("/usr/local/bin/node\n/app/Legivum.Host.dll"),
    DeploymentContractError,
  );
  assert.throws(
    () => assertNoBuildTooling("/usr/lib/dotnet-sdk/dotnet-sdk\n"),
    DeploymentContractError,
  );
});

test("runtime image carries the canonical Legivum license bundle", () => {
  assert.equal(
    assertLicenseBundle(
      [
        "/licenses/legivum/LICENSE",
        "/licenses/legivum/NOTICE",
        "/licenses/legivum/LICENSES/AGPL-3.0-only.txt",
        "/licenses/legivum/LICENSES/Apache-2.0.txt",
        "/licenses/legivum/LICENSES/PostgreSQL.txt",
      ].join("\n"),
    ),
    true,
  );
  assert.throws(
    () =>
      assertLicenseBundle(
        "/licenses/legivum/LICENSE\n/licenses/legivum/NOTICE\n",
      ),
    DeploymentContractError,
  );
});

test("runtime image declares the repository's combined license expression", () => {
  assert.equal(
    assertImageLicenseLabel("AGPL-3.0-only AND Apache-2.0"),
    "AGPL-3.0-only AND Apache-2.0",
  );
  assert.throws(
    () => assertImageLicenseLabel("AGPL-3.0-only"),
    DeploymentContractError,
  );
});

test("HTTP smoke evaluation separates shell fallback from reserved responses", () => {
  const results = evaluateHttpSmoke([
    {
      name: "root-shell",
      expectation: {
        status: 200,
        contentType: "text/html",
        containsShell: true,
        shellMarker: '<div id="root">',
      },
      response: {
        status: 200,
        contentType: "text/html; charset=utf-8",
        body: '<html><div id="root"></div></html>',
      },
    },
    {
      name: "api-json",
      expectation: {
        status: 200,
        contentType: "application/json",
        containsShell: false,
        shellMarker: '<div id="root">',
      },
      response: {
        status: 200,
        contentType: "application/json; charset=utf-8",
        body: '{"name":"Legivum"}',
      },
    },
    {
      name: "missing-asset-not-html",
      expectation: {
        status: 404,
        containsShell: false,
        shellMarker: '<div id="root">',
      },
      response: {
        status: 404,
        contentType: "application/problem+json",
        body: '{"status":404}',
      },
    },
  ]);

  assert.deepEqual(results, [
    { name: "root-shell", passed: true },
    { name: "api-json", passed: true },
    { name: "missing-asset-not-html", passed: true },
  ]);

  const failing = evaluateHttpSmoke([
    {
      name: "shell-leaked-into-api",
      expectation: {
        status: 200,
        contentType: "application/json",
        containsShell: false,
        shellMarker: '<div id="root">',
      },
      response: {
        status: 200,
        contentType: "text/html",
        body: '<div id="root"></div>',
      },
    },
  ]);
  assert.equal(failing[0].passed, false);

  assert.throws(() => evaluateHttpSmoke([]), DeploymentContractError);
});
