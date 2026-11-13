import { DeploymentContractError } from "./contract.mjs";

export const RUNTIME_TARGET = "runtime";
export const HOST_ENTRYPOINT = "Legivum.Host.dll";
export const MIGRATOR_ENTRYPOINT = "Legivum.Migrator.dll";
export const MANAGEMENT_ENTRYPOINT = "Legivum.Management.dll";
// The Management artifact is published to a segregated `management/` path so the
// admin one-shot service invokes it without colliding with the Host or Migrator.
export const MANAGEMENT_ARTIFACT_PATH = "app/management/Legivum.Management.dll";
// The runtime image pre-creates this directory owned by the shipped non-root
// user so the Data Protection named volume inherits UID 1654 ownership on first
// mount and the read-only-rootfs app can still write its key ring.
export const DATA_PROTECTION_KEY_DIRECTORY =
  "var/lib/legivum/data-protection-keys";
export const RUNTIME_OWNER_UID = "1654";

const FORBIDDEN_RUNTIME_EXECUTABLES = Object.freeze([
  "dotnet-sdk",
  "node",
  "npm",
  "pnpm",
]);

const REQUIRED_LICENSE_FILES = Object.freeze([
  "licenses/legivum/LICENSE",
  "licenses/legivum/NOTICE",
  "licenses/legivum/LICENSES/AGPL-3.0-only.txt",
  "licenses/legivum/LICENSES/Apache-2.0.txt",
  "licenses/legivum/LICENSES/PostgreSQL.txt",
  "licenses/legivum/LICENSES/SkiaSharp/LICENSE.txt",
  "licenses/legivum/LICENSES/SkiaSharp/THIRD-PARTY-NOTICES.txt",
]);

export const IMAGE_LICENSE_EXPRESSION = "AGPL-3.0-only AND Apache-2.0";

// The size budget is expressed in unpacked filesystem bytes measured inside the
// container, and the basis is recorded because it is not interchangeable:
// `docker image inspect --format '{{.Size}}'` reports compressed content under
// Docker 29's containerd store (~102 MB for this image), which would report a
// phantom shrink against an unpacked baseline and hide real growth.
//
// `bytes` is the literal output of this package's own measurement command,
// `du -s -x -B1 /` run as root inside the built `runtime` target, not a
// figure derived any other way (an earlier value here came from a Docker-28
// layer-size sum and was silently wrong by about 13.5 MB). Re-derive it by
// building the image at the revision being baselined and running:
//   docker run --rm --user 0 --entrypoint du <tag> -s -x -B1 /
// Measured on revision 06d5ca6cc4d891e88abb1a1f497db3e941f03eca.
export const IMAGE_SIZE_BASELINE = Object.freeze({
  basis: "unpacked-filesystem-bytes",
  bytes: 259_829_760,
  // The Linux cover decoder adds one 12.9 MiB native library to the Host.
  // The bounded 25% allowance covers the measured media-enabled image while
  // still failing substantial unexpected growth.
  maxGrowthRatio: 0.25,
});

// Measures the image as root because the shipped user cannot traverse the whole
// tree. `-x` is required, not cosmetic: without it du descends into /proc, /sys
// and /dev, which are separate mounts, and exits non-zero on the pseudo-files it
// cannot stat. It would also count kernel bookkeeping that is not part of the
// image.
export function createImageFootprintArguments(tag) {
  if (typeof tag !== "string" || tag.length === 0 || /\s/.test(tag)) {
    throw new DeploymentContractError("A safe image tag is required.");
  }
  return [
    "run",
    "--rm",
    "--user",
    "0",
    "--entrypoint",
    "du",
    tag,
    "-s",
    "-x",
    "-B1",
    "/",
  ];
}

// Reads the byte count from `du -s -x -B1 /`, which prints "<bytes>\t<path>".
export function parseUnpackedImageSize(rawDuOutput) {
  const match = /^\s*(\d+)\s/.exec(String(rawDuOutput ?? ""));
  if (match === null) {
    throw new DeploymentContractError(
      "The image size measurement is unreadable.",
    );
  }
  const bytes = Number(match[1]);
  if (!Number.isSafeInteger(bytes) || bytes <= 0) {
    throw new DeploymentContractError(
      "The image size measurement is not a usable byte count.",
    );
  }
  return bytes;
}

// Growth beyond the budget is a review finding, so it fails the gate rather
// than being recorded silently. Shrinking is always allowed.
export function evaluateImageSize(bytes, baseline = IMAGE_SIZE_BASELINE) {
  if (!Number.isSafeInteger(bytes) || bytes <= 0) {
    throw new DeploymentContractError(
      "The image size measurement is not a usable byte count.",
    );
  }
  const growthRatio = (bytes - baseline.bytes) / baseline.bytes;
  return {
    accepted: growthRatio <= baseline.maxGrowthRatio,
    basis: baseline.basis,
    bytes,
    baselineBytes: baseline.bytes,
    growthRatio,
  };
}

export function createImageBuildArguments({ contextPath, tag }) {
  if (typeof contextPath !== "string" || contextPath.length === 0) {
    throw new DeploymentContractError("A build context path is required.");
  }
  if (typeof tag !== "string" || !/^[a-z0-9][a-z0-9._:-]*$/.test(tag)) {
    throw new DeploymentContractError("A safe image tag is required.");
  }

  return [
    "build",
    "--target",
    RUNTIME_TARGET,
    "--tag",
    tag,
    "--file",
    "Dockerfile",
    contextPath,
  ];
}

export function parseImageInspection(rawInspectOutput) {
  let parsed;
  try {
    parsed = JSON.parse(rawInspectOutput);
  } catch {
    throw new DeploymentContractError("Image inspection output is not JSON.");
  }

  if (!Array.isArray(parsed) || parsed.length !== 1) {
    throw new DeploymentContractError(
      "Image inspection must describe exactly one image.",
    );
  }

  const image = parsed[0];
  const config = image?.Config ?? {};
  return {
    user: typeof config.User === "string" ? config.User : "",
    entrypoint: Array.isArray(config.Entrypoint) ? config.Entrypoint : [],
    command: Array.isArray(config.Cmd) ? config.Cmd : [],
    labels:
      config.Labels !== null && typeof config.Labels === "object"
        ? config.Labels
        : {},
    architecture:
      typeof image?.Architecture === "string" ? image.Architecture : "",
  };
}

export function assertRunsAsNonRoot(user) {
  const trimmed = String(user).trim();
  if (
    trimmed.length === 0 ||
    trimmed === "0" ||
    trimmed === "root" ||
    trimmed.startsWith("0:") ||
    trimmed.startsWith("root:")
  ) {
    throw new DeploymentContractError(
      "The runtime image must declare a non-root user.",
    );
  }
  return trimmed;
}

export function assertHostIsDefaultEntrypoint({ entrypoint, command }) {
  const invocation = [...entrypoint, ...command];
  if (!invocation.includes(HOST_ENTRYPOINT)) {
    throw new DeploymentContractError(
      "The default image invocation must start the Host.",
    );
  }
  if (invocation.includes(MIGRATOR_ENTRYPOINT)) {
    throw new DeploymentContractError(
      "The default image invocation must not start the Migrator.",
    );
  }
  return invocation;
}

export function assertNoBuildTooling(runtimeFileListing) {
  if (typeof runtimeFileListing !== "string") {
    throw new DeploymentContractError(
      "A runtime file listing string is required.",
    );
  }

  const entries = runtimeFileListing
    .split("\n")
    .map((line) => line.trim())
    .filter((line) => line.length > 0);
  const basenames = new Set(
    entries.map((entry) => entry.split("/").filter(Boolean).at(-1)),
  );

  const found = FORBIDDEN_RUNTIME_EXECUTABLES.filter((executable) =>
    basenames.has(executable),
  );
  if (found.length > 0) {
    throw new DeploymentContractError(
      `The runtime image must not ship build tooling: ${found.join(", ")}`,
    );
  }

  return true;
}

export function assertLicenseBundle(runtimeFileListing) {
  if (typeof runtimeFileListing !== "string") {
    throw new DeploymentContractError(
      "A runtime file listing string is required.",
    );
  }
  const entries = new Set(
    runtimeFileListing
      .split("\n")
      .map((entry) => entry.trim().replace(/^\.?\//, ""))
      .filter((entry) => entry.length > 0),
  );
  const missing = REQUIRED_LICENSE_FILES.filter((entry) => !entries.has(entry));
  if (missing.length > 0) {
    throw new DeploymentContractError(
      "The runtime image is missing the canonical Legivum license bundle.",
    );
  }
  return true;
}

function normalizeListing(runtimeFileListing) {
  if (typeof runtimeFileListing !== "string") {
    throw new DeploymentContractError(
      "A runtime file listing string is required.",
    );
  }
  return runtimeFileListing
    .split("\n")
    .map((entry) =>
      entry
        .trim()
        .replace(/^\.?\//, "")
        .replace(/\/+$/, ""),
    )
    .filter((entry) => entry.length > 0);
}

// The Management executable must ship at its own segregated runtime path so the
// admin one-shot service can invoke it. A Management dll under any other path
// (for example the Migrator directory) does not satisfy the contract.
export function assertManagementArtifact(runtimeFileListing) {
  const entries = new Set(normalizeListing(runtimeFileListing));
  if (!entries.has(MANAGEMENT_ARTIFACT_PATH)) {
    throw new DeploymentContractError(
      "The runtime image must ship the segregated Management artifact.",
    );
  }
  return true;
}

// The runtime image must pre-create the Data Protection key directory so the
// mounted named volume inherits its non-root ownership.
export function assertDataProtectionKeyDirectory(runtimeFileListing) {
  const entries = normalizeListing(runtimeFileListing);
  const present = entries.some(
    (entry) =>
      entry === DATA_PROTECTION_KEY_DIRECTORY ||
      entry.startsWith(`${DATA_PROTECTION_KEY_DIRECTORY}/`),
  );
  if (!present) {
    throw new DeploymentContractError(
      "The runtime image must pre-create the Data Protection key directory.",
    );
  }
  return true;
}

// Reads the numeric owner of a directory inside the built image as root, so the
// pre-created key directory can be proven to belong to the shipped non-root UID.
export function createDirectoryOwnerArguments(tag, directory) {
  if (typeof tag !== "string" || tag.length === 0 || /\s/.test(tag)) {
    throw new DeploymentContractError("A safe image tag is required.");
  }
  if (typeof directory !== "string" || directory.length === 0) {
    throw new DeploymentContractError("A directory path is required.");
  }
  return [
    "run",
    "--rm",
    "--user",
    "0",
    "--entrypoint",
    "stat",
    tag,
    "-c",
    "%u",
    directory,
  ];
}

export function parseDirectoryOwnerUid(rawStatOutput) {
  const match = /^\s*(\d+)\s*$/.exec(String(rawStatOutput ?? ""));
  if (match === null) {
    throw new DeploymentContractError("The directory owner uid is unreadable.");
  }
  return match[1];
}

export function assertImageLicenseLabel(value) {
  if (value !== IMAGE_LICENSE_EXPRESSION) {
    throw new DeploymentContractError(
      "The runtime image license label does not match the repository license matrix.",
    );
  }
  return value;
}

export function evaluateHttpSmoke(probes) {
  if (!Array.isArray(probes) || probes.length === 0) {
    throw new DeploymentContractError("HTTP smoke requires probes.");
  }

  return probes.map((probe) => {
    const { name, expectation, response } = probe;
    if (
      typeof name !== "string" ||
      name.length === 0 ||
      typeof expectation !== "object" ||
      expectation === null ||
      typeof response !== "object" ||
      response === null
    ) {
      throw new DeploymentContractError(
        "Every HTTP probe requires a name, expectation and response.",
      );
    }

    const statusMatches = response.status === expectation.status;
    const contentTypeMatches =
      expectation.contentType === undefined ||
      String(response.contentType ?? "").startsWith(expectation.contentType);
    const shellMatches =
      expectation.containsShell === undefined ||
      String(response.body ?? "").includes(expectation.shellMarker) ===
        expectation.containsShell;

    return {
      name,
      passed: statusMatches && contentTypeMatches && shellMatches,
    };
  });
}
