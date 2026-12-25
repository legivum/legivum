import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";

import { DeploymentContractError } from "../deployment/contract.mjs";
import {
  DISTRIBUTED_FRONTEND_PACKAGES,
  DISTRIBUTED_BUILD_OUTPUT_PACKAGES,
  DISTRIBUTED_NUGET_PACKAGES,
  RUNTIME_FRAMEWORK_VERSION,
  assertTailwindCssBanner,
  assertPnpmAuditExit,
  createSecurityInventory,
  normalizePnpmAudit,
} from "../deployment/inventory.mjs";

const expectedNuget = [
  ["Microsoft.AspNetCore.OpenApi", "10.0.4", "MIT"],
  ["Microsoft.Bcl.Cryptography", "10.0.16", "MIT"],
  ["Microsoft.EntityFrameworkCore", "10.0.11", "MIT"],
  ["Microsoft.EntityFrameworkCore.Abstractions", "10.0.11", "MIT"],
  ["Microsoft.EntityFrameworkCore.Relational", "10.0.11", "MIT"],
  ["Microsoft.Extensions.AI.Abstractions", "11.1.0", "MIT"],
  ["Microsoft.Extensions.Caching.Abstractions", "11.0.1", "MIT"],
  ["Microsoft.Extensions.Configuration.Abstractions", "11.0.1", "MIT"],
  ["Microsoft.Extensions.DependencyInjection.Abstractions", "11.0.1", "MIT"],
  ["Microsoft.Extensions.Diagnostics.Abstractions", "11.0.1", "MIT"],
  ["Microsoft.Extensions.FileProviders.Abstractions", "11.0.1", "MIT"],
  ["Microsoft.Extensions.Hosting.Abstractions", "11.0.1", "MIT"],
  ["Microsoft.Extensions.Logging.Abstractions", "11.0.1", "MIT"],
  ["Microsoft.Extensions.Options", "11.0.1", "MIT"],
  ["Microsoft.Extensions.Primitives", "11.0.1", "MIT"],
  ["Microsoft.IdentityModel.Abstractions", "8.19.2", "MIT"],
  ["Microsoft.IdentityModel.JsonWebTokens", "8.19.2", "MIT"],
  ["Microsoft.IdentityModel.Logging", "8.19.2", "MIT"],
  ["Microsoft.IdentityModel.Protocols", "8.19.2", "MIT"],
  ["Microsoft.IdentityModel.Tokens", "8.19.2", "MIT"],
  ["Microsoft.OpenApi", "2.7.5", "MIT"],
  ["ModelContextProtocol", "2.5.0", "Apache-2.0"],
  ["ModelContextProtocol.AspNetCore", "2.5.0", "Apache-2.0"],
  ["ModelContextProtocol.Core", "2.5.0", "Apache-2.0"],
  ["Npgsql", "10.0.3", "PostgreSQL"],
  ["Npgsql.EntityFrameworkCore.PostgreSQL", "10.0.3", "PostgreSQL"],
  ["OpenIddict.Abstractions", "7.7.0", "Apache-2.0"],
  ["OpenIddict.Core", "7.7.0", "Apache-2.0"],
  ["OpenIddict.EntityFrameworkCore", "7.7.0", "Apache-2.0"],
  ["OpenIddict.EntityFrameworkCore.Models", "7.7.0", "Apache-2.0"],
  ["OpenIddict.Server", "7.7.0", "Apache-2.0"],
  ["OpenIddict.Server.AspNetCore", "7.7.0", "Apache-2.0"],
  ["OpenIddict.Server.DataProtection", "7.7.0", "Apache-2.0"],
  ["OpenIddict.Validation", "7.7.0", "Apache-2.0"],
  ["OpenIddict.Validation.AspNetCore", "7.7.0", "Apache-2.0"],
  ["OpenIddict.Validation.DataProtection", "7.7.0", "Apache-2.0"],
  ["OpenIddict.Validation.ServerIntegration", "7.7.0", "Apache-2.0"],
  ["OpenTelemetry", "1.17.0", "Apache-2.0"],
  ["OpenTelemetry.Api", "1.17.0", "Apache-2.0"],
  ["OpenTelemetry.Api.ProviderBuilderExtensions", "1.17.0", "Apache-2.0"],
  ["OpenTelemetry.Exporter.OpenTelemetryProtocol", "1.17.0", "Apache-2.0"],
  ["OpenTelemetry.Extensions.Hosting", "1.17.0", "Apache-2.0"],
  ["OpenTelemetry.Instrumentation.AspNetCore", "1.17.0", "Apache-2.0"],
  ["SkiaSharp", "4.152.1", "MIT"],
  ["SkiaSharp.NativeAssets.Linux.NoDependencies", "4.152.1", "MIT"],
  ["System.Diagnostics.DiagnosticSource", "11.0.1", "MIT"],
];

const expectedFrontend = [
  ["@babel/runtime", "7.29.7", "MIT"],
  ["@capacitor/android", "8.5.1", "MIT"],
  ["@capacitor/core", "8.5.1", "MIT"],
  ["@capacitor-mlkit/barcode-scanning", "8.2.1", "Apache-2.0"],
  ["@fontsource-variable/atkinson-hyperlegible-next", "5.3.0", "OFL-1.1"],
  ["@fontsource-variable/literata", "5.3.0", "OFL-1.1"],
  ["@remix-run/route-pattern", "0.22.1", "MIT"],
  ["@types/react", "19.2.17", "MIT"],
  ["@types/react-dom", "19.2.3", "MIT"],
  ["@zxing/browser", "0.2.1", "MIT"],
  ["@zxing/library", "0.23.0", "Apache-2.0"],
  ["@zxing/text-encoding", "0.9.0", "MIT"],
  ["bmp-js", "0.1.0", "MIT"],
  ["cookie-es", "3.1.1", "MIT"],
  ["csstype", "3.2.3", "MIT"],
  ["dexie", "4.4.5", "Apache-2.0"],
  ["html-parse-stringify", "4.0.1", "MIT"],
  ["i18next", "26.3.6", "MIT"],
  ["idb-keyval", "6.3.0", "Apache-2.0"],
  ["is-url", "1.2.4", "MIT"],
  ["node-fetch", "2.7.0", "MIT"],
  ["openapi-fetch", "0.17.0", "MIT"],
  ["openapi-typescript-helpers", "0.1.0", "MIT"],
  ["opencollective-postinstall", "2.0.3", "MIT"],
  ["react", "19.2.8", "MIT"],
  ["react-dom", "19.2.8", "MIT"],
  ["react-i18next", "17.0.11", "MIT"],
  ["react-router", "8.5.2", "MIT"],
  ["regenerator-runtime", "0.13.11", "MIT"],
  ["scheduler", "0.27.0", "MIT"],
  ["tesseract.js", "7.0.0", "Apache-2.0"],
  ["tesseract.js-core", "7.0.0", "Apache-2.0"],
  ["tr46", "0.0.3", "MIT"],
  ["ts-custom-error", "3.3.1", "MIT"],
  ["tslib", "2.8.1", "0BSD"],
  ["typescript", "6.0.3", "Apache-2.0"],
  ["use-sync-external-store", "1.6.0", "MIT"],
  ["wasm-feature-detect", "1.9.0", "Apache-2.0"],
  ["webidl-conversions", "3.0.1", "BSD-2-Clause"],
  ["whatwg-url", "5.0.0", "MIT"],
  ["workbox-core", "7.4.1", "MIT"],
  ["workbox-precaching", "7.4.1", "MIT"],
  ["workbox-routing", "7.4.1", "MIT"],
  ["workbox-strategies", "7.4.1", "MIT"],
  ["zlibjs", "0.3.1", "MIT"],
];

const expectedBuildOutput = [
  ["tailwindcss", "4.3.3", "MIT"],
  ["workbox-core", "7.4.1", "MIT"],
  ["workbox-precaching", "7.4.1", "MIT"],
  ["workbox-routing", "7.4.1", "MIT"],
  ["workbox-strategies", "7.4.1", "MIT"],
];

function packageEntry(name, version, ecosystem) {
  const encoded = ecosystem === "npm" ? name.replace("@", "%40") : name;
  return {
    Name: name,
    Version: version,
    Identifier: { PURL: `pkg:${ecosystem}/${encoded}@${version}` },
  };
}

function reportFixture() {
  const nuget = expectedNuget.map(([name, version]) =>
    packageEntry(name, version, "nuget"),
  );
  return {
    frontendPackageManifest: {
      dependencies: Object.fromEntries(
        expectedBuildOutput
          .filter(([name]) => name !== "tailwindcss")
          .map(([name, version]) => [name, version]),
      ),
      devDependencies: { tailwindcss: "4.3.3" },
    },
    repositoryReport: {
      Results: [
        {
          Target: "pnpm-lock.yaml",
          Packages: [
            ...expectedFrontend.map(([name, version]) =>
              packageEntry(name, version, "npm"),
            ),
            ...expectedBuildOutput.map(([name, version]) =>
              packageEntry(name, version, "npm"),
            ),
          ],
        },
      ],
    },
    imageReport: {
      Results: [
        {
          Target: "/scan/image/legivum.tar (ubuntu 24.04)",
          Class: "os-pkgs",
          Packages: [
            {
              Name: "base-files",
              Version: "13ubuntu10.4",
              Licenses: ["GPL-2.0-or-later", "MIT"],
              Identifier: {
                PURL: "pkg:deb/ubuntu/base-files@13ubuntu10.4?arch=amd64&distro=ubuntu-24.04",
              },
            },
          ],
        },
        { Target: "app/Legivum.Host.deps.json", Packages: nuget },
        {
          Target: "app/migrator/Legivum.Migrator.deps.json",
          Packages: [nuget.find((entry) => entry.Name === "Npgsql")],
        },
        // The shared framework the base image ships. Real scans report these,
        // and their version is the only visible signal that the digest-pinned
        // aspnet reference moved.
        {
          Target: `usr/share/dotnet/shared/Microsoft.AspNetCore.App/${RUNTIME_FRAMEWORK_VERSION}/Microsoft.AspNetCore.App.deps.json`,
        },
        {
          Target: `usr/share/dotnet/shared/Microsoft.NETCore.App/${RUNTIME_FRAMEWORK_VERSION}/Microsoft.NETCore.App.deps.json`,
        },
      ],
    },
  };
}

function noticeFixture() {
  return [
    ...DISTRIBUTED_NUGET_PACKAGES,
    ...DISTRIBUTED_FRONTEND_PACKAGES,
    ...DISTRIBUTED_BUILD_OUTPUT_PACKAGES,
  ]
    .map(
      ({ name, version, license, source }) =>
        `- ${name} ${version} | ${license} | ${source}`,
    )
    .join("\n");
}

const dockerfile = `
FROM node:24.18.0-bookworm-slim@sha256:${"a".repeat(64)} AS web-build
FROM mcr.microsoft.com/dotnet/sdk:10.0.100@sha256:${"b".repeat(64)} AS build
FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:${"c".repeat(64)} AS runtime
`;
const composeSources = [
  { name: "compose.yaml", content: "image: postgres:18.4-alpine" },
];

test("distributed dependency contract is exact, versioned and licensed", () => {
  assert.deepEqual(
    DISTRIBUTED_NUGET_PACKAGES.map(({ name, version, license }) => [
      name,
      version,
      license,
    ]),
    expectedNuget,
  );
  assert.deepEqual(
    DISTRIBUTED_FRONTEND_PACKAGES.map(({ name, version, license }) => [
      name,
      version,
      license,
    ]),
    expectedFrontend,
  );
  assert.deepEqual(
    DISTRIBUTED_BUILD_OUTPUT_PACKAGES.map(({ name, version, license }) => [
      name,
      version,
      license,
    ]),
    expectedBuildOutput,
  );
  for (const dependency of [
    ...DISTRIBUTED_NUGET_PACKAGES,
    ...DISTRIBUTED_FRONTEND_PACKAGES,
    ...DISTRIBUTED_BUILD_OUTPUT_PACKAGES,
  ]) {
    assert.match(dependency.source, /^https:\/\//);
  }
});

test("inventory is deterministic, sorted, deduplicated and records truthful image pinning", () => {
  const reports = reportFixture();
  const first = createSecurityInventory({
    ...reports,
    dockerfile,
    composeSources,
    notice: noticeFixture(),
  });
  const second = createSecurityInventory({
    frontendPackageManifest: reports.frontendPackageManifest,
    repositoryReport: {
      Results: [...reports.repositoryReport.Results].reverse(),
    },
    imageReport: { Results: [...reports.imageReport.Results].reverse() },
    dockerfile,
    composeSources,
    notice: noticeFixture(),
  });

  assert.deepEqual(second, first);
  assert.deepEqual(
    first.components.map(({ purl }) => purl),
    [...first.components.map(({ purl }) => purl)].sort(),
  );
  assert.equal(first.distributed.buildOutput.length, 5);
  assert.deepEqual(first.distributed.buildOutput[0], {
    name: "tailwindcss",
    version: "4.3.3",
    license: "MIT",
    source: "https://github.com/tailwindlabs/tailwindcss",
  });
  assert.deepEqual(
    first.components.find(({ name }) => name === "base-files").licenseEvidence,
    {
      status: "reported",
      expressions: ["GPL-2.0-or-later", "MIT"],
      sources: ["image-all.json"],
    },
  );
  assert.deepEqual(
    first.components.find(({ name }) => name === "react").licenseEvidence,
    {
      status: "reported",
      expressions: ["MIT"],
      sources: ["NOTICE"],
    },
  );
  assert.deepEqual(first.containerImages.at(-1).licenseEvidence, {
    status: "reported-at-package-level",
    source: "image-all.json",
  });
  assert.deepEqual(first.containerImages[0].licenseEvidence, {
    status: "unreported",
    source: null,
  });
  assert.equal(
    new Set(first.components.map(({ purl }) => purl)).size,
    first.components.length,
  );
  assert.equal(JSON.stringify(first).includes("/scan/"), false);
  assert.equal(JSON.stringify(first).includes("/tmp/"), false);
  assert.deepEqual(
    first.containerImages.map(({ role, reference, pinning }) => [
      role,
      reference,
      pinning,
    ]),
    [
      ["compose-service", "postgres:18.4-alpine", "version-tag"],
      [
        "docker-build",
        `mcr.microsoft.com/dotnet/sdk:10.0.100@sha256:${"b".repeat(64)}`,
        "digest",
      ],
      [
        "docker-build",
        `node:24.18.0-bookworm-slim@sha256:${"a".repeat(64)}`,
        "digest",
      ],
      [
        "docker-runtime",
        `mcr.microsoft.com/dotnet/aspnet:10.0@sha256:${"c".repeat(64)}`,
        "digest",
      ],
    ],
  );
});

test("inventory fails closed on missing targets, malformed packages and drift", () => {
  const base = reportFixture();
  const input = {
    ...base,
    dockerfile,
    composeSources,
    notice: noticeFixture(),
  };
  assert.throws(
    () =>
      createSecurityInventory({
        ...input,
        repositoryReport: { Results: [] },
      }),
    DeploymentContractError,
  );
  assert.throws(
    () =>
      createSecurityInventory({
        ...input,
        frontendPackageManifest: {
          dependencies: base.frontendPackageManifest.dependencies,
          devDependencies: { tailwindcss: "4.1.18" },
        },
      }),
    DeploymentContractError,
  );
  assert.throws(
    () =>
      createSecurityInventory({
        ...input,
        frontendPackageManifest: {
          dependencies: {
            ...base.frontendPackageManifest.dependencies,
            "workbox-core": "7.4.0",
          },
          devDependencies: base.frontendPackageManifest.devDependencies,
        },
      }),
    DeploymentContractError,
  );
  for (const invalidReference of [
    "/postgres:18.4",
    "../postgres:18.4",
    "registry.example/../postgres:18.4",
    "registry.example\\postgres:18.4",
    "https://registry.example/postgres:18.4",
    "user@registry.example/postgres:18.4",
    "postgres:18.4\u0000next",
  ]) {
    assert.throws(
      () =>
        createSecurityInventory({
          ...input,
          composeSources: [
            { name: "compose.yaml", content: `image: ${invalidReference}` },
          ],
        }),
      DeploymentContractError,
    );
  }
  assert.throws(
    () =>
      createSecurityInventory({
        ...input,
        imageReport: {
          Results: base.imageReport.Results.map((result) =>
            result.Target === "app/Legivum.Host.deps.json"
              ? {
                  ...result,
                  Packages: [
                    ...result.Packages,
                    packageEntry("Unexpected.Runtime", "1.0.0", "nuget"),
                  ],
                }
              : result,
          ),
        },
      }),
    DeploymentContractError,
  );
  assert.throws(
    () =>
      createSecurityInventory({
        ...input,
        repositoryReport: {
          Results: [
            {
              ...base.repositoryReport.Results[0],
              Target: "/tmp/private/pnpm-lock.yaml",
            },
          ],
        },
      }),
    DeploymentContractError,
  );
  assert.throws(
    () =>
      createSecurityInventory({
        ...input,
        imageReport: {
          Results: base.imageReport.Results.map((result, index) =>
            index === 0
              ? {
                  ...result,
                  Packages: [{ Name: "base-files", Version: "1" }],
                }
              : result,
          ),
        },
      }),
    DeploymentContractError,
  );
  assert.throws(
    () =>
      createSecurityInventory({
        ...input,
        repositoryReport: {
          Results: [
            {
              ...base.repositoryReport.Results[0],
              Packages: base.repositoryReport.Results[0].Packages.filter(
                ({ Name }) => Name !== "react",
              ),
            },
          ],
        },
      }),
    DeploymentContractError,
  );
  assert.throws(
    () => createSecurityInventory({ ...input, notice: "incomplete" }),
    DeploymentContractError,
  );
  assert.throws(
    () =>
      createSecurityInventory({
        ...input,
        dockerfile: dockerfile.replace(/@sha256:[a]+/, ""),
      }),
    DeploymentContractError,
  );
});

test("known NOTICE licenses reject every conflicting reported expression", () => {
  const base = reportFixture();
  const withReactLicenses = (licenses) => ({
    ...base,
    repositoryReport: {
      Results: base.repositoryReport.Results.map((result) => ({
        ...result,
        Packages: result.Packages.map((entry) =>
          entry.Name === "react" ? { ...entry, Licenses: licenses } : entry,
        ),
      })),
    },
    dockerfile,
    composeSources,
    notice: noticeFixture(),
  });

  assert.throws(
    () => createSecurityInventory(withReactLicenses(["MIT", "GPL-3.0-only"])),
    (error) =>
      error instanceof DeploymentContractError &&
      error.message ===
        "Reported package license evidence conflicts with NOTICE.",
  );

  const duplicate = createSecurityInventory(withReactLicenses(["MIT", "MIT"]));
  assert.deepEqual(
    duplicate.components.find(({ name }) => name === "react").licenseEvidence,
    {
      status: "reported",
      expressions: ["MIT"],
      sources: ["NOTICE", "repository.json"],
    },
  );
});

test("pnpm production audit normalization retains only safe deterministic fields", () => {
  const normalized = normalizePnpmAudit(
    {
      advisories: {
        123456: {
          id: 123456,
          module_name: "react",
          severity: "moderate",
          vulnerable_versions: ">=19.0.0 <19.2.9",
          title: "must not persist",
          url: "https://example.invalid/private-query",
          findings: [{ version: "19.2.8", paths: ["apps/web>react"] }],
        },
      },
      metadata: {
        totalDependencies: DISTRIBUTED_FRONTEND_PACKAGES.length,
        vulnerabilities: {
          info: 0,
          low: 0,
          moderate: 1,
          high: 0,
          critical: 0,
        },
      },
    },
    DISTRIBUTED_FRONTEND_PACKAGES,
  );
  assert.deepEqual(normalized, {
    schemaVersion: 1,
    command: "pnpm audit --prod --json",
    counts: { info: 0, low: 0, moderate: 1, high: 0, critical: 0, total: 1 },
    advisories: [
      {
        id: "123456",
        package: "react",
        version: "19.2.8",
        range: ">=19.0.0 <19.2.9",
        severity: "moderate",
      },
    ],
  });
  assert.equal(JSON.stringify(normalized).includes("private-query"), false);
  assert.equal(JSON.stringify(normalized).includes("node_modules"), false);
});

test("pnpm audit fails HIGH or CRITICAL and correlates process exit", () => {
  const clean = normalizePnpmAudit(
    {
      advisories: {},
      metadata: {
        totalDependencies: DISTRIBUTED_FRONTEND_PACKAGES.length,
        vulnerabilities: {
          info: 0,
          low: 0,
          moderate: 0,
          high: 0,
          critical: 0,
        },
      },
    },
    DISTRIBUTED_FRONTEND_PACKAGES,
  );
  assert.equal(assertPnpmAuditExit(0, clean), true);
  assert.throws(() => assertPnpmAuditExit(1, clean), DeploymentContractError);

  const high = {
    ...clean,
    counts: { ...clean.counts, high: 1, total: 1 },
  };
  assert.throws(() => assertPnpmAuditExit(1, high), DeploymentContractError);
});

test("pnpm audit rejects production graph and installed-version drift", () => {
  const report = {
    advisories: {
      123456: {
        id: 123456,
        module_name: "react",
        severity: "moderate",
        vulnerable_versions: ">=19",
        findings: [{ version: "18.0.0", paths: ["redacted"] }],
      },
    },
    metadata: {
      totalDependencies: DISTRIBUTED_FRONTEND_PACKAGES.length,
      vulnerabilities: {
        info: 0,
        low: 0,
        moderate: 1,
        high: 0,
        critical: 0,
      },
    },
  };
  assert.throws(
    () => normalizePnpmAudit(report, DISTRIBUTED_FRONTEND_PACKAGES),
    DeploymentContractError,
  );
  assert.throws(
    () =>
      normalizePnpmAudit(
        {
          advisories: {},
          metadata: {
            totalDependencies: DISTRIBUTED_FRONTEND_PACKAGES.length + 1,
            vulnerabilities: {
              info: 0,
              low: 0,
              moderate: 0,
              high: 0,
              critical: 0,
            },
          },
        },
        DISTRIBUTED_FRONTEND_PACKAGES,
      ),
    DeploymentContractError,
  );
});

test("pnpm audit rejects unsafe advisory identifiers and ranges", () => {
  const base = {
    advisories: {
      123456: {
        id: 123456,
        module_name: "react",
        severity: "moderate",
        vulnerable_versions: ">=19 <20",
        findings: [{ version: "19.2.8", paths: ["redacted"] }],
      },
    },
    metadata: {
      totalDependencies: DISTRIBUTED_FRONTEND_PACKAGES.length,
      vulnerabilities: {
        info: 0,
        low: 0,
        moderate: 1,
        high: 0,
        critical: 0,
      },
    },
  };
  for (const unsafeId of [
    "../123",
    "path/123",
    "path\\123",
    "x\n123",
    "x".repeat(129),
  ]) {
    assert.throws(
      () =>
        normalizePnpmAudit(
          {
            ...base,
            advisories: {
              [unsafeId]: { ...base.advisories["123456"], id: unsafeId },
            },
          },
          DISTRIBUTED_FRONTEND_PACKAGES,
        ),
      DeploymentContractError,
    );
  }
  for (const unsafeRange of [
    "../19",
    "/tmp/19",
    "19\\20",
    "19\n20",
    "x".repeat(513),
  ]) {
    assert.throws(
      () =>
        normalizePnpmAudit(
          {
            ...base,
            advisories: {
              123456: {
                ...base.advisories["123456"],
                vulnerable_versions: unsafeRange,
              },
            },
          },
          DISTRIBUTED_FRONTEND_PACKAGES,
        ),
      DeploymentContractError,
    );
  }
});

test("Tailwind build-output evidence is derived from the emitted CSS banner", () => {
  assert.deepEqual(
    assertTailwindCssBanner(
      "/*! tailwindcss v4.3.3 | MIT License | https://tailwindcss.com */\n.x{}",
    ),
    { name: "tailwindcss", version: "4.3.3", license: "MIT" },
  );
  for (const css of [
    ".x{}",
    "/*! tailwindcss v4.1.18 | MIT License | https://tailwindcss.com */",
    "/*! tailwindcss v4.3.3 | GPL License | https://tailwindcss.com */",
  ]) {
    assert.throws(() => assertTailwindCssBanner(css), DeploymentContractError);
  }
});

test("the PostgreSQL license file retains both exact Npgsql copyright notices", async () => {
  const license = await readFile(
    new URL("../../LICENSES/PostgreSQL.txt", import.meta.url),
    "utf8",
  );
  assert.match(license, /Copyright \(c\) 2002-2025, Npgsql/);
  assert.match(license, /Copyright \(c\) 2002-2021, Npgsql/);
  assert.equal(
    license.match(/Permission to use, copy, modify, and distribute/g)?.length,
    2,
  );
  assert.equal(
    license.match(/NPGSQL SPECIFICALLY DISCLAIMS ANY WARRANTIES/g)?.length,
    2,
  );
});

function inventoryInput(overrides = {}) {
  return {
    ...reportFixture(),
    dockerfile,
    composeSources,
    notice: noticeFixture(),
    ...overrides,
  };
}

test("a moved base image is caught through the shared framework version", () => {
  // The inventory component total is not stable across environments and gates
  // nothing, so the digest-pinned base image is guarded here instead.
  const input = inventoryInput();
  input.imageReport.Results = input.imageReport.Results.map((result) => ({
    ...result,
    Target: result.Target.replace(
      `/${RUNTIME_FRAMEWORK_VERSION}/`,
      "/10.0.14/",
    ),
  }));

  assert.throws(
    () => createSecurityInventory(input),
    /shared framework version drifted/,
    "a newer runtime in the base image must fail the gate",
  );
});

test("a missing shared framework target fails closed", () => {
  const input = inventoryInput();
  input.imageReport.Results = input.imageReport.Results.filter(
    (result) => !result.Target.startsWith("usr/share/dotnet/shared/"),
  );

  assert.throws(
    () => createSecurityInventory(input),
    /missing its shared framework target/,
    "the gate must not silently pass when the evidence is absent",
  );
});
