import assert from "node:assert/strict";
import test from "node:test";

import { DeploymentContractError } from "../deployment/contract.mjs";
import {
  DATA_PROTECTION_KEY_DIRECTORY,
  HOST_ENTRYPOINT,
  IMAGE_SIZE_BASELINE,
  MANAGEMENT_ENTRYPOINT,
  MIGRATOR_ENTRYPOINT,
  RUNTIME_OWNER_UID,
  RUNTIME_TARGET,
  assertDataProtectionKeyDirectory,
  assertHostIsDefaultEntrypoint,
  assertImageLicenseLabel,
  assertLicenseBundle,
  assertManagementArtifact,
  assertNoBuildTooling,
  createDirectoryOwnerArguments,
  createImageFootprintArguments,
  evaluateImageSize,
  parseDirectoryOwnerUid,
  parseUnpackedImageSize,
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

test("runtime image ships the segregated Management artifact", () => {
  assert.equal(
    assertManagementArtifact(
      [
        "/app/Legivum.Host.dll",
        "/app/migrator/Legivum.Migrator.dll",
        `/app/management/${MANAGEMENT_ENTRYPOINT}`,
      ].join("\n"),
    ),
    true,
  );
  // The Host directory alone, without a segregated management/ path, must fail.
  assert.throws(
    () =>
      assertManagementArtifact(
        "/app/Legivum.Host.dll\n/app/migrator/Legivum.Migrator.dll\n",
      ),
    DeploymentContractError,
  );
  // The Migrator path must not satisfy the Management assertion.
  assert.throws(
    () => assertManagementArtifact(`/app/migrator/${MANAGEMENT_ENTRYPOINT}\n`),
    DeploymentContractError,
  );
});

test("runtime image pre-creates the Data Protection key directory", () => {
  assert.equal(
    assertDataProtectionKeyDirectory(
      ["/app/Legivum.Host.dll", `${DATA_PROTECTION_KEY_DIRECTORY}/`].join("\n"),
    ),
    true,
  );
  assert.throws(
    () => assertDataProtectionKeyDirectory("/app/Legivum.Host.dll\n"),
    DeploymentContractError,
  );
});

test("the key directory owner probe reads the fixed runtime uid", () => {
  const args = createDirectoryOwnerArguments(
    "legivum-smoke:abc",
    `/${DATA_PROTECTION_KEY_DIRECTORY}`,
  );
  assert.deepEqual(args.slice(0, 6), [
    "run",
    "--rm",
    "--user",
    "0",
    "--entrypoint",
    "stat",
  ]);
  assert.ok(args.includes("-c"));
  assert.ok(args.includes("%u"));

  assert.equal(parseDirectoryOwnerUid("1654\n"), RUNTIME_OWNER_UID);
  assert.equal(parseDirectoryOwnerUid("  1654  "), RUNTIME_OWNER_UID);
  for (const unusable of ["", "root\n", "abc", null]) {
    assert.throws(
      () => parseDirectoryOwnerUid(unusable),
      DeploymentContractError,
      `must reject ${JSON.stringify(unusable)}`,
    );
  }

  for (const unsafe of ["", "tag space", 42, null]) {
    assert.throws(
      () => createDirectoryOwnerArguments(unsafe, "/x"),
      DeploymentContractError,
    );
  }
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
        "/licenses/legivum/LICENSES/SkiaSharp/LICENSE.txt",
        "/licenses/legivum/LICENSES/SkiaSharp/THIRD-PARTY-NOTICES.txt",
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

test("the image size baseline records the basis it was measured on", () => {
  // Docker 29's containerd store reports compressed content from
  // `docker image inspect`, so a bare number is not comparable. The basis is
  // part of the contract, not a comment.
  assert.equal(IMAGE_SIZE_BASELINE.basis, "unpacked-filesystem-bytes");
  assert.ok(Number.isSafeInteger(IMAGE_SIZE_BASELINE.bytes));
  assert.equal(IMAGE_SIZE_BASELINE.maxGrowthRatio, 0.25);
});

test("the baseline value is the package's own measurement, not a layer sum", () => {
  // An earlier baseline (246_659_140) was a Docker-28 layer-size sum rather
  // than output from this package's own du -x command, and was silently wrong
  // by about 13.5 MB. `du -s -x -B1 /` against the built runtime image and
  // against the pinned base image alone (measured directly, on revision
  // 06d5ca6cc4d891e88abb1a1f497db3e941f03eca) gave 259_829_760 and
  // 242_872_320 respectively, so the baseline must fall in the narrow gap the
  // application layers actually add on top of the base image, not below it.
  const measuredBaseImageBytes = 242_872_320;
  assert.ok(
    IMAGE_SIZE_BASELINE.bytes > measuredBaseImageBytes,
    "the full image cannot be smaller than the base image alone",
  );
  assert.equal(IMAGE_SIZE_BASELINE.bytes, 259_829_760);
});

test("du output is parsed and unusable measurements are rejected", () => {
  assert.equal(parseUnpackedImageSize("246659140\t/\n"), 246_659_140);
  assert.equal(parseUnpackedImageSize("  1024 /"), 1024);

  for (const unusable of ["", "  ", "not-a-number /", "0\t/", "-5\t/", null]) {
    assert.throws(
      () => parseUnpackedImageSize(unusable),
      /image size measurement/,
      `must reject ${JSON.stringify(unusable)}`,
    );
  }
});

test("image growth beyond the recorded budget fails the gate", () => {
  const baseline = IMAGE_SIZE_BASELINE.bytes;

  assert.equal(evaluateImageSize(baseline).accepted, true);
  // Shrinking is always fine.
  assert.equal(evaluateImageSize(Math.round(baseline * 0.5)).accepted, true);
  // Exactly at the budget still passes; a byte past it does not.
  const limit = Math.floor(baseline * (1 + IMAGE_SIZE_BASELINE.maxGrowthRatio));
  assert.equal(evaluateImageSize(limit).accepted, true);
  assert.equal(evaluateImageSize(limit + 1_000_000).accepted, false);

  const measured = evaluateImageSize(Math.round(baseline * 1.05));
  assert.equal(measured.basis, "unpacked-filesystem-bytes");
  assert.ok(measured.growthRatio > 0.04 && measured.growthRatio < 0.06);
});

test("the footprint measurement stays on the image filesystem", () => {
  const args = createImageFootprintArguments("legivum-smoke:abc123");

  // -x keeps du on the image filesystem. Without it du descends into /proc,
  // /sys and /dev, exits non-zero on pseudo-files, and counts bytes that are
  // not part of the image at all.
  assert.ok(args.includes("-x"), "du must not cross into pseudo filesystems");
  assert.ok(args.includes("-B1"), "the measurement must be in bytes");
  assert.deepEqual(args.slice(0, 6), [
    "run",
    "--rm",
    "--user",
    "0",
    "--entrypoint",
    "du",
  ]);
  assert.equal(args.at(-1), "/");

  for (const unsafe of ["", "tag with space", 42, null]) {
    assert.throws(
      () => createImageFootprintArguments(unsafe),
      /safe image tag/,
      `must reject ${JSON.stringify(unsafe)}`,
    );
  }
});
