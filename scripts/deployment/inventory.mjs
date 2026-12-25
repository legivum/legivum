import { DeploymentContractError } from "./contract.mjs";

const HTTPS_SOURCE = /^https:\/\/[^\s]+$/;
const CONTROL_CHARACTER = /[\u0000-\u001f\u007f]/;
const IMAGE_NAME_COMPONENT = /^[a-z0-9]+(?:[._-][a-z0-9]+)*$/;
const IMAGE_REGISTRY =
  /^(?:localhost|[a-z0-9](?:[a-z0-9.-]*[a-z0-9])?)(?::[1-9][0-9]{0,4})?$/;
const IMAGE_TAG = /^[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}$/;
const SAFE_ADVISORY_ID = /^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$/;
const REQUIRED_IMAGE_TARGETS = Object.freeze([
  "app/Legivum.Host.deps.json",
  "app/migrator/Legivum.Migrator.deps.json",
]);

function dependency(name, version, license, source) {
  return Object.freeze({ name, version, license, source });
}

export const DISTRIBUTED_NUGET_PACKAGES = Object.freeze([
  dependency(
    "Microsoft.AspNetCore.OpenApi",
    "10.0.4",
    "MIT",
    "https://github.com/dotnet/aspnetcore",
  ),
  dependency(
    "Microsoft.Bcl.Cryptography",
    "10.0.16",
    "MIT",
    "https://github.com/dotnet/runtime",
  ),
  dependency(
    "Microsoft.EntityFrameworkCore",
    "10.0.11",
    "MIT",
    "https://github.com/dotnet/efcore",
  ),
  dependency(
    "Microsoft.EntityFrameworkCore.Abstractions",
    "10.0.11",
    "MIT",
    "https://github.com/dotnet/efcore",
  ),
  dependency(
    "Microsoft.EntityFrameworkCore.Relational",
    "10.0.11",
    "MIT",
    "https://github.com/dotnet/efcore",
  ),
  dependency(
    "Microsoft.Extensions.AI.Abstractions",
    "11.1.0",
    "MIT",
    "https://github.com/dotnet/extensions",
  ),
  dependency(
    "Microsoft.Extensions.Caching.Abstractions",
    "11.0.1",
    "MIT",
    "https://github.com/dotnet/dotnet",
  ),
  dependency(
    "Microsoft.Extensions.Configuration.Abstractions",
    "11.0.1",
    "MIT",
    "https://github.com/dotnet/dotnet",
  ),
  dependency(
    "Microsoft.Extensions.DependencyInjection.Abstractions",
    "11.0.1",
    "MIT",
    "https://github.com/dotnet/dotnet",
  ),
  dependency(
    "Microsoft.Extensions.Diagnostics.Abstractions",
    "11.0.1",
    "MIT",
    "https://github.com/dotnet/dotnet",
  ),
  dependency(
    "Microsoft.Extensions.FileProviders.Abstractions",
    "11.0.1",
    "MIT",
    "https://github.com/dotnet/dotnet",
  ),
  dependency(
    "Microsoft.Extensions.Hosting.Abstractions",
    "11.0.1",
    "MIT",
    "https://github.com/dotnet/dotnet",
  ),
  dependency(
    "Microsoft.Extensions.Logging.Abstractions",
    "11.0.1",
    "MIT",
    "https://github.com/dotnet/dotnet",
  ),
  dependency(
    "Microsoft.Extensions.Options",
    "11.0.1",
    "MIT",
    "https://github.com/dotnet/dotnet",
  ),
  dependency(
    "Microsoft.Extensions.Primitives",
    "11.0.1",
    "MIT",
    "https://github.com/dotnet/dotnet",
  ),
  dependency(
    "Microsoft.IdentityModel.Abstractions",
    "8.19.2",
    "MIT",
    "https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet",
  ),
  dependency(
    "Microsoft.IdentityModel.JsonWebTokens",
    "8.19.2",
    "MIT",
    "https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet",
  ),
  dependency(
    "Microsoft.IdentityModel.Logging",
    "8.19.2",
    "MIT",
    "https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet",
  ),
  dependency(
    "Microsoft.IdentityModel.Protocols",
    "8.19.2",
    "MIT",
    "https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet",
  ),
  dependency(
    "Microsoft.IdentityModel.Tokens",
    "8.19.2",
    "MIT",
    "https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet",
  ),
  dependency(
    "Microsoft.OpenApi",
    "2.7.5",
    "MIT",
    "https://github.com/microsoft/OpenAPI.NET",
  ),
  dependency(
    "ModelContextProtocol",
    "2.5.0",
    "Apache-2.0",
    "https://github.com/modelcontextprotocol/csharp-sdk",
  ),
  dependency(
    "ModelContextProtocol.AspNetCore",
    "2.5.0",
    "Apache-2.0",
    "https://github.com/modelcontextprotocol/csharp-sdk",
  ),
  dependency(
    "ModelContextProtocol.Core",
    "2.5.0",
    "Apache-2.0",
    "https://github.com/modelcontextprotocol/csharp-sdk",
  ),
  dependency(
    "Npgsql",
    "10.0.3",
    "PostgreSQL",
    "https://github.com/npgsql/npgsql",
  ),
  dependency(
    "Npgsql.EntityFrameworkCore.PostgreSQL",
    "10.0.3",
    "PostgreSQL",
    "https://github.com/npgsql/efcore.pg",
  ),
  dependency(
    "OpenIddict.Abstractions",
    "7.7.0",
    "Apache-2.0",
    "https://github.com/openiddict/openiddict-core",
  ),
  dependency(
    "OpenIddict.Core",
    "7.7.0",
    "Apache-2.0",
    "https://github.com/openiddict/openiddict-core",
  ),
  dependency(
    "OpenIddict.EntityFrameworkCore",
    "7.7.0",
    "Apache-2.0",
    "https://github.com/openiddict/openiddict-core",
  ),
  dependency(
    "OpenIddict.EntityFrameworkCore.Models",
    "7.7.0",
    "Apache-2.0",
    "https://github.com/openiddict/openiddict-core",
  ),
  dependency(
    "OpenIddict.Server",
    "7.7.0",
    "Apache-2.0",
    "https://github.com/openiddict/openiddict-core",
  ),
  dependency(
    "OpenIddict.Server.AspNetCore",
    "7.7.0",
    "Apache-2.0",
    "https://github.com/openiddict/openiddict-core",
  ),
  dependency(
    "OpenIddict.Server.DataProtection",
    "7.7.0",
    "Apache-2.0",
    "https://github.com/openiddict/openiddict-core",
  ),
  dependency(
    "OpenIddict.Validation",
    "7.7.0",
    "Apache-2.0",
    "https://github.com/openiddict/openiddict-core",
  ),
  dependency(
    "OpenIddict.Validation.AspNetCore",
    "7.7.0",
    "Apache-2.0",
    "https://github.com/openiddict/openiddict-core",
  ),
  dependency(
    "OpenIddict.Validation.DataProtection",
    "7.7.0",
    "Apache-2.0",
    "https://github.com/openiddict/openiddict-core",
  ),
  dependency(
    "OpenIddict.Validation.ServerIntegration",
    "7.7.0",
    "Apache-2.0",
    "https://github.com/openiddict/openiddict-core",
  ),
  dependency(
    "OpenTelemetry",
    "1.17.0",
    "Apache-2.0",
    "https://github.com/open-telemetry/opentelemetry-dotnet",
  ),
  dependency(
    "OpenTelemetry.Api",
    "1.17.0",
    "Apache-2.0",
    "https://github.com/open-telemetry/opentelemetry-dotnet",
  ),
  dependency(
    "OpenTelemetry.Api.ProviderBuilderExtensions",
    "1.17.0",
    "Apache-2.0",
    "https://github.com/open-telemetry/opentelemetry-dotnet",
  ),
  dependency(
    "OpenTelemetry.Exporter.OpenTelemetryProtocol",
    "1.17.0",
    "Apache-2.0",
    "https://github.com/open-telemetry/opentelemetry-dotnet",
  ),
  dependency(
    "OpenTelemetry.Extensions.Hosting",
    "1.17.0",
    "Apache-2.0",
    "https://github.com/open-telemetry/opentelemetry-dotnet",
  ),
  dependency(
    "OpenTelemetry.Instrumentation.AspNetCore",
    "1.17.0",
    "Apache-2.0",
    "https://github.com/open-telemetry/opentelemetry-dotnet",
  ),
  dependency(
    "SkiaSharp",
    "4.152.1",
    "MIT",
    "https://github.com/mono/SkiaSharp",
  ),
  dependency(
    "SkiaSharp.NativeAssets.Linux.NoDependencies",
    "4.152.1",
    "MIT",
    "https://github.com/mono/SkiaSharp",
  ),
  dependency(
    "System.Diagnostics.DiagnosticSource",
    "11.0.1",
    "MIT",
    "https://github.com/dotnet/dotnet",
  ),
]);

export const DISTRIBUTED_FRONTEND_PACKAGES = Object.freeze([
  dependency(
    "@babel/runtime",
    "7.29.7",
    "MIT",
    "https://github.com/babel/babel",
  ),
  dependency(
    "@capacitor/android",
    "8.5.1",
    "MIT",
    "https://github.com/ionic-team/capacitor",
  ),
  dependency(
    "@capacitor/core",
    "8.5.1",
    "MIT",
    "https://github.com/ionic-team/capacitor",
  ),
  dependency(
    "@capacitor-mlkit/barcode-scanning",
    "8.2.1",
    "Apache-2.0",
    "https://github.com/capawesome-team/capacitor-mlkit",
  ),
  dependency(
    "@fontsource-variable/atkinson-hyperlegible-next",
    "5.3.0",
    "OFL-1.1",
    "https://github.com/fontsource/font-files/tree/main/fonts/variable/atkinson-hyperlegible-next",
  ),
  dependency(
    "@fontsource-variable/literata",
    "5.3.0",
    "OFL-1.1",
    "https://github.com/fontsource/font-files/tree/main/fonts/variable/literata",
  ),
  dependency(
    "@remix-run/route-pattern",
    "0.22.1",
    "MIT",
    "https://github.com/remix-run/remix/tree/main/packages/route-pattern",
  ),
  dependency(
    "@types/react",
    "19.2.17",
    "MIT",
    "https://github.com/DefinitelyTyped/DefinitelyTyped/tree/master/types/react",
  ),
  dependency(
    "@types/react-dom",
    "19.2.3",
    "MIT",
    "https://github.com/DefinitelyTyped/DefinitelyTyped/tree/master/types/react-dom",
  ),
  dependency(
    "@zxing/browser",
    "0.2.1",
    "MIT",
    "https://github.com/zxing-js/browser",
  ),
  dependency(
    "@zxing/library",
    "0.23.0",
    "Apache-2.0",
    "https://github.com/zxing-js/library",
  ),
  dependency(
    "@zxing/text-encoding",
    "0.9.0",
    "MIT",
    "https://github.com/zxing-js/text-encoding",
  ),
  dependency("bmp-js", "0.1.0", "MIT", "https://github.com/shaozilee/bmp-js"),
  dependency("cookie-es", "3.1.1", "MIT", "https://github.com/unjs/cookie-es"),
  dependency("csstype", "3.2.3", "MIT", "https://github.com/frenic/csstype"),
  dependency(
    "dexie",
    "4.4.5",
    "Apache-2.0",
    "https://github.com/dexie/Dexie.js",
  ),
  dependency(
    "html-parse-stringify",
    "4.0.1",
    "MIT",
    "https://github.com/HenningM/html-parse-stringify",
  ),
  dependency("i18next", "26.3.6", "MIT", "https://github.com/i18next/i18next"),
  dependency(
    "idb-keyval",
    "6.3.0",
    "Apache-2.0",
    "https://github.com/jakearchibald/idb-keyval",
  ),
  dependency("is-url", "1.2.4", "MIT", "https://github.com/segmentio/is-url"),
  dependency(
    "node-fetch",
    "2.7.0",
    "MIT",
    "https://github.com/node-fetch/node-fetch",
  ),
  dependency(
    "openapi-fetch",
    "0.17.0",
    "MIT",
    "https://github.com/openapi-ts/openapi-typescript",
  ),
  dependency(
    "openapi-typescript-helpers",
    "0.1.0",
    "MIT",
    "https://github.com/openapi-ts/openapi-typescript",
  ),
  dependency(
    "opencollective-postinstall",
    "2.0.3",
    "MIT",
    "https://github.com/opencollective/opencollective-postinstall",
  ),
  dependency("react", "19.2.8", "MIT", "https://github.com/facebook/react"),
  dependency("react-dom", "19.2.8", "MIT", "https://github.com/facebook/react"),
  dependency(
    "react-i18next",
    "17.0.11",
    "MIT",
    "https://github.com/i18next/react-i18next",
  ),
  dependency(
    "react-router",
    "8.5.2",
    "MIT",
    "https://github.com/remix-run/react-router",
  ),
  dependency(
    "regenerator-runtime",
    "0.13.11",
    "MIT",
    "https://github.com/facebook/regenerator",
  ),
  dependency("scheduler", "0.27.0", "MIT", "https://github.com/facebook/react"),
  dependency(
    "tesseract.js",
    "7.0.0",
    "Apache-2.0",
    "https://github.com/naptha/tesseract.js",
  ),
  dependency(
    "tesseract.js-core",
    "7.0.0",
    "Apache-2.0",
    "https://github.com/naptha/tesseract.js-core",
  ),
  dependency("tr46", "0.0.3", "MIT", "https://github.com/Sebmaster/tr46.js"),
  dependency(
    "ts-custom-error",
    "3.3.1",
    "MIT",
    "https://github.com/adriengibrat/ts-custom-error",
  ),
  dependency("tslib", "2.8.1", "0BSD", "https://github.com/microsoft/tslib"),
  dependency(
    "typescript",
    "6.0.3",
    "Apache-2.0",
    "https://github.com/microsoft/TypeScript",
  ),
  dependency(
    "use-sync-external-store",
    "1.6.0",
    "MIT",
    "https://github.com/facebook/react",
  ),
  dependency(
    "wasm-feature-detect",
    "1.9.0",
    "Apache-2.0",
    "https://github.com/GoogleChromeLabs/wasm-feature-detect",
  ),
  dependency(
    "webidl-conversions",
    "3.0.1",
    "BSD-2-Clause",
    "https://github.com/jsdom/webidl-conversions",
  ),
  dependency(
    "whatwg-url",
    "5.0.0",
    "MIT",
    "https://github.com/jsdom/whatwg-url",
  ),
  dependency(
    "workbox-core",
    "7.4.1",
    "MIT",
    "https://github.com/GoogleChrome/workbox",
  ),
  dependency(
    "workbox-precaching",
    "7.4.1",
    "MIT",
    "https://github.com/GoogleChrome/workbox",
  ),
  dependency(
    "workbox-routing",
    "7.4.1",
    "MIT",
    "https://github.com/GoogleChrome/workbox",
  ),
  dependency(
    "workbox-strategies",
    "7.4.1",
    "MIT",
    "https://github.com/GoogleChrome/workbox",
  ),
  dependency("zlibjs", "0.3.1", "MIT", "https://github.com/imaya/zlib.js"),
]);

export const DISTRIBUTED_BUILD_OUTPUT_PACKAGES = Object.freeze([
  dependency(
    "tailwindcss",
    "4.3.3",
    "MIT",
    "https://github.com/tailwindlabs/tailwindcss",
  ),
  dependency(
    "workbox-core",
    "7.4.1",
    "MIT",
    "https://github.com/GoogleChrome/workbox",
  ),
  dependency(
    "workbox-precaching",
    "7.4.1",
    "MIT",
    "https://github.com/GoogleChrome/workbox",
  ),
  dependency(
    "workbox-routing",
    "7.4.1",
    "MIT",
    "https://github.com/GoogleChrome/workbox",
  ),
  dependency(
    "workbox-strategies",
    "7.4.1",
    "MIT",
    "https://github.com/GoogleChrome/workbox",
  ),
]);

const ALL_KNOWN_DISTRIBUTED_PACKAGES = Object.freeze([
  ...DISTRIBUTED_NUGET_PACKAGES,
  ...DISTRIBUTED_FRONTEND_PACKAGES,
  ...DISTRIBUTED_BUILD_OUTPUT_PACKAGES,
]);
const KNOWN_LICENSES = new Map(
  ALL_KNOWN_DISTRIBUTED_PACKAGES.map((entry) => [
    `${entry.name}@${entry.version}`,
    entry.license,
  ]),
);

function compareText(left, right) {
  return left < right ? -1 : left > right ? 1 : 0;
}

function requireObject(value, message) {
  if (value === null || typeof value !== "object" || Array.isArray(value)) {
    throw new DeploymentContractError(message);
  }
  return value;
}

function requireResults(report, label) {
  requireObject(report, `The ${label} inventory report is malformed.`);
  if (!Array.isArray(report.Results)) {
    throw new DeploymentContractError(
      `The ${label} inventory report is missing Results.`,
    );
  }
  return report.Results;
}

function validateDependencyContract(entries) {
  const keys = new Set();
  for (const entry of entries) {
    if (
      typeof entry.name !== "string" ||
      entry.name.length === 0 ||
      typeof entry.version !== "string" ||
      entry.version.length === 0 ||
      typeof entry.license !== "string" ||
      entry.license.length === 0 ||
      typeof entry.source !== "string" ||
      !HTTPS_SOURCE.test(entry.source)
    ) {
      throw new DeploymentContractError(
        "A distributed dependency record is incomplete.",
      );
    }
    const key = `${entry.name}@${entry.version}`;
    if (keys.has(key)) {
      throw new DeploymentContractError(
        "The distributed dependency contract contains a duplicate.",
      );
    }
    keys.add(key);
  }
}

function normalizeReportedLicenses(item, source) {
  const knownLicense = KNOWN_LICENSES.get(`${item.Name}@${item.Version}`);
  if (item.Licenses !== undefined && !Array.isArray(item.Licenses)) {
    throw new DeploymentContractError(
      "A reported inventory license collection is malformed.",
    );
  }
  const reported = [...new Set(item.Licenses ?? [])].sort(compareText);
  if (
    reported.some(
      (license) =>
        typeof license !== "string" ||
        license.length === 0 ||
        license.length > 256 ||
        CONTROL_CHARACTER.test(license),
    )
  ) {
    throw new DeploymentContractError(
      "A reported inventory license expression is unsafe.",
    );
  }
  if (
    knownLicense !== undefined &&
    reported.length > 0 &&
    reported.some((license) => license !== knownLicense)
  ) {
    throw new DeploymentContractError(
      "Reported package license evidence conflicts with NOTICE.",
    );
  }
  const expressions = knownLicense === undefined ? reported : [knownLicense];
  const sources = [
    ...(knownLicense === undefined ? [] : ["NOTICE"]),
    ...(reported.length === 0
      ? []
      : [source === "image" ? "image-all.json" : "repository.json"]),
  ];
  return {
    expressions,
    sources: [...new Set(sources)].sort(compareText),
  };
}

function normalizeTarget(result, source) {
  const target = result.Target;
  if (source === "image" && result.Class === "os-pkgs") {
    return "runtime-os";
  }
  if (
    target.startsWith("/") ||
    target.includes("\\") ||
    target.split("/").some((segment) => segment === "..")
  ) {
    throw new DeploymentContractError(
      `A ${source} inventory target is not repository-relative and stable.`,
    );
  }
  return target;
}

function normalizePackages(results, source) {
  const components = [];
  for (const result of results) {
    requireObject(result, `A ${source} inventory target is malformed.`);
    if (typeof result.Target !== "string" || result.Target.length === 0) {
      throw new DeploymentContractError(
        `A ${source} inventory target is missing its name.`,
      );
    }
    const target = normalizeTarget(result, source);
    if (result.Packages === undefined) {
      continue;
    }
    if (!Array.isArray(result.Packages)) {
      throw new DeploymentContractError(
        `A ${source} inventory package collection is malformed.`,
      );
    }
    for (const item of result.Packages) {
      requireObject(item, `A ${source} inventory package is malformed.`);
      const purl = item.Identifier?.PURL;
      if (
        typeof item.Name !== "string" ||
        item.Name.length === 0 ||
        typeof item.Version !== "string" ||
        item.Version.length === 0 ||
        typeof purl !== "string" ||
        !purl.startsWith("pkg:")
      ) {
        throw new DeploymentContractError(
          "Every inventory package requires a name, version and PURL.",
        );
      }
      components.push({
        name: item.Name,
        version: item.Version,
        purl,
        location: `${source}:${target}`,
        licenseEvidence: normalizeReportedLicenses(item, source),
      });
    }
  }
  return components;
}

function mergeComponents(entries) {
  const byPurl = new Map();
  for (const entry of entries) {
    const existing = byPurl.get(entry.purl);
    if (
      existing &&
      (existing.name !== entry.name || existing.version !== entry.version)
    ) {
      throw new DeploymentContractError(
        "An inventory PURL identifies conflicting packages.",
      );
    }
    if (existing) {
      existing.locations.add(entry.location);
      entry.licenseEvidence.expressions.forEach((license) =>
        existing.licenseExpressions.add(license),
      );
      entry.licenseEvidence.sources.forEach((source) =>
        existing.licenseSources.add(source),
      );
    } else {
      byPurl.set(entry.purl, {
        name: entry.name,
        version: entry.version,
        purl: entry.purl,
        locations: new Set([entry.location]),
        licenseExpressions: new Set(entry.licenseEvidence.expressions),
        licenseSources: new Set(entry.licenseEvidence.sources),
      });
    }
  }
  return [...byPurl.values()]
    .sort((left, right) => compareText(left.purl, right.purl))
    .map((entry) => ({
      name: entry.name,
      version: entry.version,
      purl: entry.purl,
      locations: [...entry.locations].sort(compareText),
      licenseEvidence: {
        status: entry.licenseExpressions.size > 0 ? "reported" : "unreported",
        expressions: [...entry.licenseExpressions].sort(compareText),
        sources: [...entry.licenseSources].sort(compareText),
      },
    }));
}

function assertExpectedTargets(repositoryResults, imageResults) {
  if (
    !repositoryResults.some((result) => result?.Target === "pnpm-lock.yaml")
  ) {
    throw new DeploymentContractError(
      "The repository inventory is missing pnpm-lock.yaml.",
    );
  }
  for (const target of REQUIRED_IMAGE_TARGETS) {
    if (!imageResults.some((result) => result?.Target === target)) {
      throw new DeploymentContractError(
        `The image inventory is missing ${target}.`,
      );
    }
  }
  if (!imageResults.some((result) => result?.Class === "os-pkgs")) {
    throw new DeploymentContractError(
      "The image inventory is missing its operating-system target.",
    );
  }
}

function assertExpectedDependencies(results, expected, targetPredicate, label) {
  const available = new Set(
    results
      .filter(targetPredicate)
      .flatMap((result) =>
        Array.isArray(result.Packages) ? result.Packages : [],
      )
      .map((entry) => `${entry?.Name}@${entry?.Version}`),
  );
  for (const entry of expected) {
    if (!available.has(`${entry.name}@${entry.version}`)) {
      throw new DeploymentContractError(
        `The ${label} distributed dependency inventory is incomplete or drifted.`,
      );
    }
  }
}

// The shared framework version baked into the ASP.NET base image. It is the
// only visible signal that the digest-pinned `aspnet:10.0` reference moved, so
// it is asserted rather than merely counted: the inventory total itself is not
// stable across environments and gates nothing.
export const RUNTIME_FRAMEWORK_VERSION = "10.0.16";

const RUNTIME_FRAMEWORK_TARGET =
  /^usr\/share\/dotnet\/shared\/(?:Microsoft\.AspNetCore\.App|Microsoft\.NETCore\.App)\/(\d+\.\d+\.\d+)\//;

function assertRuntimeFrameworkVersion(imageResults) {
  const observed = new Set();
  for (const result of imageResults) {
    const match = RUNTIME_FRAMEWORK_TARGET.exec(String(result?.Target ?? ""));
    if (match !== null) {
      observed.add(match[1]);
    }
  }

  if (observed.size === 0) {
    throw new DeploymentContractError(
      "The image inventory is missing its shared framework target.",
    );
  }
  if (observed.size !== 1 || !observed.has(RUNTIME_FRAMEWORK_VERSION)) {
    throw new DeploymentContractError(
      "The runtime shared framework version drifted from the pinned base image.",
    );
  }
}

function assertExactRuntimeNugetGraph(imageResults) {
  const expected = new Set(
    DISTRIBUTED_NUGET_PACKAGES.map((entry) => `${entry.name}@${entry.version}`),
  );
  const observed = new Set(
    imageResults
      .filter((result) => REQUIRED_IMAGE_TARGETS.includes(result.Target))
      .flatMap((result) =>
        Array.isArray(result.Packages) ? result.Packages : [],
      )
      .filter((entry) => !String(entry?.Name ?? "").startsWith("Legivum."))
      .map((entry) => `${entry?.Name}@${entry?.Version}`),
  );
  if (
    observed.size !== expected.size ||
    [...observed].some((entry) => !expected.has(entry))
  ) {
    throw new DeploymentContractError(
      "The published NuGet dependency graph is incomplete or drifted.",
    );
  }
}

function assertNoticeCoverage(notice, entries) {
  if (typeof notice !== "string") {
    throw new DeploymentContractError(
      "NOTICE content is required for inventory validation.",
    );
  }
  for (const entry of entries) {
    const record = `- ${entry.name} ${entry.version} | ${entry.license} | ${entry.source}`;
    if (!notice.includes(record)) {
      throw new DeploymentContractError(
        "NOTICE does not cover every distributed dependency.",
      );
    }
  }
}

function buildOutputComponents(frontendPackageManifest) {
  requireObject(
    frontendPackageManifest,
    "The frontend package manifest is required for build-output inventory.",
  );
  const dependencies = requireObject(
    frontendPackageManifest.dependencies,
    "The frontend production dependency map is required for build-output inventory.",
  );
  const devDependencies = requireObject(
    frontendPackageManifest.devDependencies,
    "The frontend development dependency map is required for build-output inventory.",
  );
  return DISTRIBUTED_BUILD_OUTPUT_PACKAGES.map((entry) => {
    const declaredVersion =
      entry.name === "tailwindcss"
        ? devDependencies[entry.name]
        : dependencies[entry.name];
    if (declaredVersion !== entry.version) {
      throw new DeploymentContractError(
        "The build-output distributed dependency inventory is incomplete or drifted.",
      );
    }
    return {
      name: entry.name,
      version: entry.version,
      purl: `pkg:npm/${entry.name}@${entry.version}`,
      location: "build-output:apps/web/dist",
      licenseEvidence: { expressions: [entry.license], sources: ["NOTICE"] },
    };
  });
}

function parseOciReference(reference, { digestRequired }) {
  if (
    typeof reference !== "string" ||
    reference.length === 0 ||
    reference.length > 512 ||
    CONTROL_CHARACTER.test(reference) ||
    reference.includes("\\") ||
    reference.includes("://") ||
    reference.startsWith("/")
  ) {
    throw new DeploymentContractError(
      "A literal OCI image reference is unsafe.",
    );
  }
  const at = reference.indexOf("@");
  if (at !== reference.lastIndexOf("@")) {
    throw new DeploymentContractError(
      "A literal OCI image reference is unsafe.",
    );
  }
  const digest = at === -1 ? null : reference.slice(at + 1);
  const taggedName = at === -1 ? reference : reference.slice(0, at);
  if (
    (digestRequired && !/^sha256:[0-9a-f]{64}$/.test(digest ?? "")) ||
    (!digestRequired &&
      digest !== null &&
      !/^sha256:[0-9a-f]{64}$/.test(digest))
  ) {
    throw new DeploymentContractError(
      digestRequired
        ? "Every Dockerfile base image must be digest-pinned."
        : "A literal Compose image digest is malformed.",
    );
  }

  const lastSlash = taggedName.lastIndexOf("/");
  const lastColon = taggedName.lastIndexOf(":");
  const hasTag = lastColon > lastSlash;
  const name = hasTag ? taggedName.slice(0, lastColon) : taggedName;
  const tag = hasTag ? taggedName.slice(lastColon + 1) : null;
  const segments = name.split("/");
  if (
    segments.some(
      (segment) =>
        segment.length === 0 ||
        segment === "." ||
        segment === ".." ||
        segment.includes("@"),
    ) ||
    (tag !== null && !IMAGE_TAG.test(tag))
  ) {
    throw new DeploymentContractError(
      "A literal OCI image reference is unsafe.",
    );
  }
  const firstIsRegistry =
    segments.length > 1 &&
    (segments[0].includes(".") ||
      segments[0].includes(":") ||
      segments[0] === "localhost");
  const nameSegments = firstIsRegistry ? segments.slice(1) : segments;
  if (
    (firstIsRegistry && !IMAGE_REGISTRY.test(segments[0])) ||
    nameSegments.length === 0 ||
    nameSegments.some((segment) => !IMAGE_NAME_COMPONENT.test(segment))
  ) {
    throw new DeploymentContractError(
      "A literal OCI image reference is unsafe.",
    );
  }
  if (digest === null && (tag === null || tag.toLowerCase() === "latest")) {
    throw new DeploymentContractError(
      "A literal Compose image must use a version tag or digest.",
    );
  }
  return digest === null ? "version-tag" : "digest";
}

function licenseEvidenceForImage(role) {
  return role === "docker-runtime"
    ? { status: "reported-at-package-level", source: "image-all.json" }
    : { status: "unreported", source: null };
}

function parseDockerImages(dockerfile) {
  if (typeof dockerfile !== "string" || dockerfile.length === 0) {
    throw new DeploymentContractError(
      "Dockerfile content is required for inventory validation.",
    );
  }
  const entries = [];
  for (const line of dockerfile.split(/\r?\n/)) {
    const match = line.match(/^\s*FROM\s+(\S+)(?:\s+AS\s+(\S+))?\s*$/i);
    if (!match) {
      continue;
    }
    const [, reference, alias = ""] = match;
    parseOciReference(reference, { digestRequired: true });
    const role =
      alias.toLowerCase() === "runtime" ? "docker-runtime" : "docker-build";
    entries.push({
      role,
      reference,
      pinning: "digest",
      licenseEvidence: licenseEvidenceForImage(role),
    });
  }
  if (
    entries.length === 0 ||
    !entries.some(({ role }) => role === "docker-runtime")
  ) {
    throw new DeploymentContractError(
      "Dockerfile inventory must include a runtime base image.",
    );
  }
  return entries;
}

function parseComposeImages(composeSources) {
  if (!Array.isArray(composeSources) || composeSources.length === 0) {
    throw new DeploymentContractError(
      "Compose sources are required for inventory validation.",
    );
  }
  const entries = [];
  for (const source of composeSources) {
    if (
      source === null ||
      typeof source !== "object" ||
      typeof source.name !== "string" ||
      source.name.length === 0 ||
      typeof source.content !== "string"
    ) {
      throw new DeploymentContractError(
        "A Compose inventory source is malformed.",
      );
    }
    for (const line of source.content.split(/\r?\n/)) {
      const match = line.match(/^\s*image:\s*([^\s#]+)\s*(?:#.*)?$/);
      if (!match || match[1].includes("${")) {
        continue;
      }
      const reference = match[1];
      const pinning = parseOciReference(reference, { digestRequired: false });
      entries.push({
        role: "compose-service",
        reference,
        pinning,
        licenseEvidence: licenseEvidenceForImage("compose-service"),
      });
    }
  }
  return entries;
}

function normalizeContainerImages(dockerfile, composeSources) {
  const unique = new Map();
  for (const entry of [
    ...parseDockerImages(dockerfile),
    ...parseComposeImages(composeSources),
  ]) {
    unique.set(`${entry.role}\0${entry.reference}`, entry);
  }
  return [...unique.values()].sort(
    (left, right) =>
      compareText(left.role, right.role) ||
      compareText(left.reference, right.reference),
  );
}

export function createSecurityInventory({
  repositoryReport,
  imageReport,
  frontendPackageManifest,
  dockerfile,
  composeSources,
  notice,
}) {
  validateDependencyContract(DISTRIBUTED_NUGET_PACKAGES);
  validateDependencyContract(DISTRIBUTED_FRONTEND_PACKAGES);
  validateDependencyContract(DISTRIBUTED_BUILD_OUTPUT_PACKAGES);
  const repositoryResults = requireResults(repositoryReport, "repository");
  const imageResults = requireResults(imageReport, "image");
  assertExpectedTargets(repositoryResults, imageResults);
  assertExpectedDependencies(
    repositoryResults,
    DISTRIBUTED_FRONTEND_PACKAGES,
    (result) => result.Target === "pnpm-lock.yaml",
    "frontend",
  );
  assertExpectedDependencies(
    imageResults,
    DISTRIBUTED_NUGET_PACKAGES,
    (result) => REQUIRED_IMAGE_TARGETS.includes(result.Target),
    "NuGet",
  );
  assertExactRuntimeNugetGraph(imageResults);
  assertRuntimeFrameworkVersion(imageResults);
  assertNoticeCoverage(notice, [
    ...DISTRIBUTED_NUGET_PACKAGES,
    ...DISTRIBUTED_FRONTEND_PACKAGES,
    ...DISTRIBUTED_BUILD_OUTPUT_PACKAGES,
  ]);

  return {
    schemaVersion: 1,
    components: mergeComponents([
      ...normalizePackages(repositoryResults, "repository"),
      ...normalizePackages(imageResults, "image"),
      ...buildOutputComponents(frontendPackageManifest),
    ]),
    distributed: {
      frontend: DISTRIBUTED_FRONTEND_PACKAGES.map((entry) => ({ ...entry })),
      buildOutput: DISTRIBUTED_BUILD_OUTPUT_PACKAGES.map((entry) => ({
        ...entry,
      })),
      nuget: DISTRIBUTED_NUGET_PACKAGES.map((entry) => ({ ...entry })),
    },
    containerImages: normalizeContainerImages(dockerfile, composeSources),
  };
}

export function assertTailwindCssBanner(css) {
  if (typeof css !== "string" || css.length > 32 * 1024 * 1024) {
    throw new DeploymentContractError("A bounded CSS asset is required.");
  }
  const expected = DISTRIBUTED_BUILD_OUTPUT_PACKAGES[0];
  const banner = `/*! tailwindcss v${expected.version} | ${expected.license} License | https://tailwindcss.com */`;
  if (!css.includes(banner)) {
    throw new DeploymentContractError(
      "The production CSS is missing the expected Tailwind license banner.",
    );
  }
  return {
    name: expected.name,
    version: expected.version,
    license: expected.license,
  };
}

function requireCount(counts, name) {
  const value = counts[name];
  if (!Number.isSafeInteger(value) || value < 0) {
    throw new DeploymentContractError(
      "The pnpm audit vulnerability counts are malformed.",
    );
  }
  return value;
}

function isSafeAdvisoryId(value) {
  return typeof value === "string" && SAFE_ADVISORY_ID.test(value);
}

function isSafeAdvisoryRange(value) {
  return (
    typeof value === "string" &&
    value.length > 0 &&
    value.length <= 512 &&
    value.trim() === value &&
    !CONTROL_CHARACTER.test(value) &&
    !value.includes("/") &&
    !value.includes("\\") &&
    !value.includes("..")
  );
}

export function normalizePnpmAudit(report, productionDependencies) {
  requireObject(report, "The pnpm audit report is malformed.");
  if (!Array.isArray(productionDependencies)) {
    throw new DeploymentContractError(
      "The production dependency contract is required.",
    );
  }
  validateDependencyContract(productionDependencies);
  const rawAdvisories = requireObject(
    report.advisories,
    "The pnpm audit advisory map is malformed.",
  );
  const rawCounts = requireObject(
    report.metadata?.vulnerabilities,
    "The pnpm audit vulnerability counts are missing.",
  );
  if (
    !Number.isSafeInteger(report.metadata.totalDependencies) ||
    report.metadata.totalDependencies !== productionDependencies.length
  ) {
    throw new DeploymentContractError(
      "The pnpm production dependency count is incomplete or drifted.",
    );
  }
  const severityNames = ["info", "low", "moderate", "high", "critical"];
  const counts = Object.fromEntries(
    severityNames.map((name) => [name, requireCount(rawCounts, name)]),
  );
  counts.total = severityNames.reduce((total, name) => total + counts[name], 0);

  const versions = new Map(
    productionDependencies.map((entry) => [entry.name, entry.version]),
  );
  const advisories = [];
  const observedCounts = Object.fromEntries(
    severityNames.map((name) => [name, 0]),
  );
  for (const [advisoryKey, advisory] of Object.entries(rawAdvisories)) {
    requireObject(advisory, "A pnpm audit advisory is malformed.");
    const packageName = advisory.module_name;
    if (typeof packageName !== "string" || !versions.has(packageName)) {
      throw new DeploymentContractError(
        "A pnpm audit package is outside the production inventory.",
      );
    }
    const id = advisory.id;
    const normalizedId =
      typeof id === "string" || Number.isSafeInteger(id) ? String(id) : "";
    if (
      !severityNames.includes(advisory.severity) ||
      !isSafeAdvisoryId(normalizedId) ||
      normalizedId !== advisoryKey ||
      !isSafeAdvisoryRange(advisory.vulnerable_versions)
    ) {
      throw new DeploymentContractError("A pnpm audit advisory is incomplete.");
    }
    if (
      !Array.isArray(advisory.findings) ||
      advisory.findings.length === 0 ||
      advisory.findings.some(
        (finding) =>
          finding === null ||
          typeof finding !== "object" ||
          finding.version !== versions.get(packageName),
      )
    ) {
      throw new DeploymentContractError(
        "A pnpm audit advisory does not match the installed production version.",
      );
    }
    observedCounts[advisory.severity] += 1;
    advisories.push({
      id: normalizedId,
      package: packageName,
      version: versions.get(packageName),
      range: advisory.vulnerable_versions,
      severity: advisory.severity,
    });
  }
  for (const severity of severityNames) {
    if (counts[severity] !== observedCounts[severity]) {
      throw new DeploymentContractError(
        "The pnpm audit vulnerability counts are inconsistent.",
      );
    }
  }
  advisories.sort(
    (left, right) =>
      compareText(left.package, right.package) ||
      compareText(left.version, right.version) ||
      compareText(left.id, right.id),
  );
  return {
    schemaVersion: 1,
    command: "pnpm audit --prod --json",
    counts,
    advisories,
  };
}

export function assertPnpmAuditExit(exitCode, normalizedAudit) {
  if (!Number.isSafeInteger(exitCode) || exitCode < 0) {
    throw new DeploymentContractError(
      "The pnpm audit process did not report a valid exit code.",
    );
  }
  const counts = normalizedAudit?.counts;
  if (counts === undefined) {
    throw new DeploymentContractError(
      "Normalized pnpm audit evidence is required.",
    );
  }
  const expectedExit = counts.total > 0 ? 1 : 0;
  if (exitCode !== expectedExit) {
    throw new DeploymentContractError(
      "The pnpm audit exit code does not match its report.",
    );
  }
  if (counts.high > 0 || counts.critical > 0) {
    throw new DeploymentContractError(
      "The production dependency audit found HIGH or CRITICAL vulnerabilities.",
    );
  }
  return true;
}
