import { createHash, randomBytes } from "node:crypto";
import { createReadStream } from "node:fs";
import {
  copyFile,
  lstat,
  mkdir,
  mkdtemp,
  readFile,
  readdir,
  readlink,
  rm,
  stat,
  symlink,
  writeFile,
} from "node:fs/promises";
import { tmpdir } from "node:os";
import path from "node:path";
import { pipeline } from "node:stream/promises";
import { fileURLToPath } from "node:url";

import {
  DeploymentContractError,
  TRIVY_IMAGE,
  assertRequiredRepositoryPaths,
  completeScenarioRun,
  runBoundedProcess,
  safeFailureMessage,
  summarizeProcessResult,
  validateTrivyDatabaseMetadata,
} from "./contract.mjs";
import { createImageBuildArguments } from "./image.mjs";
import {
  DISTRIBUTED_FRONTEND_PACKAGES,
  assertPnpmAuditExit,
  createSecurityInventory,
  normalizePnpmAudit,
} from "./inventory.mjs";
import { Deadline } from "./deadline.mjs";
import {
  CANARY_REPORT_NAME,
  DATABASE_METADATA_ARTIFACT,
  IMAGE_ALL_REPORT_NAME,
  IMAGE_FIXED_REPORT_NAME,
  MAX_METADATA_BYTES,
  MAX_REPORT_BYTES,
  REPOSITORY_REPORT_NAME,
  SCAN_CANARY_MOUNT,
  SCAN_IMAGE_TAR_MOUNT,
  SCAN_WORKSPACE_MOUNT,
  TRIVY_DB_REPOSITORY,
  aggregateSanitizedFailures,
  assertScanExit,
  assertSupportedWorkspaceEntry,
  buildDatabaseEvidence,
  computeEffectiveWorkspaceFiles,
  coordinateSecurityRun,
  countHighCriticalVulnerabilities,
  countRepositoryFindings,
  createCanaryScanArguments,
  createDatabaseDownloadArguments,
  createImageAllScanArguments,
  createImageFixedScanArguments,
  createRepositoryScanArguments,
  createScannerRunArguments,
  evaluateSecurityFindings,
  finalizeStagedEvidence,
  parseNulSeparated,
  parseTrivyDatabaseMetadata,
  parseTrivyReport,
  reportHasSecretFinding,
  requireStepSuccess,
  selectUnpublishedEvidencePaths,
  stagedSummary,
  createWorkflowJsonArguments,
  createWorkflowLintArguments,
} from "./security.mjs";
import {
  evaluateAggregateJob,
  evaluateManifestCorrespondence,
  evaluateToolchainDerivation,
  evaluateWorkflowPolicy,
} from "./workflow.mjs";

const scriptDirectory = path.dirname(fileURLToPath(import.meta.url));
const repositoryRoot = path.resolve(scriptDirectory, "../..");
const securityArtifactRoot = path.join(repositoryRoot, "artifacts", "security");

const BUILD_TIMEOUT_MS = 15 * 60 * 1000;
const IMAGE_SAVE_TIMEOUT_MS = 5 * 60 * 1000;
const WORKSPACE_TIMEOUT_MS = 60 * 1000;
const DOCKER_TIMEOUT_MS = 60 * 1000;
// Each scanner container is capped above Trivy's own 10-minute `--timeout` so a
// genuine scan finishes while a hung container is still killed.
const SCANNER_TIMEOUT_MS = 12 * 60 * 1000;
const DEPENDENCY_AUDIT_TIMEOUT_MS = 5 * 60 * 1000;
// The whole scan phase (DB download, repository, two image scans, canary) runs
// under one shared budget so no single call — nor the aggregate — is unbounded.
const SCAN_PHASE_BUDGET_MS = 30 * 60 * 1000;

// Runs a bounded Docker subprocess. Raw stdout/stderr never surface: they can
// carry an absolute path or a secret canary, so only the non-secret subcommand
// token and the exit code reach a stable error.
async function docker(
  args,
  {
    timeoutMs = DOCKER_TIMEOUT_MS,
    allowFailure = false,
    cwd = repositoryRoot,
  } = {},
) {
  const result = await runBoundedProcess("docker", args, { cwd, timeoutMs });
  if (!allowFailure && result.exitCode !== 0) {
    throw new DeploymentContractError(summarizeProcessResult(args[0], result));
  }
  return result;
}

// Runs a bounded git command from the repository root, failing closed on any
// non-zero exit so a broken listing can never yield an empty (vacuously clean)
// workspace.
async function git(args) {
  const result = await runBoundedProcess(
    "git",
    ["-C", repositoryRoot, ...args],
    {
      cwd: repositoryRoot,
      timeoutMs: WORKSPACE_TIMEOUT_MS,
    },
  );
  return requireStepSuccess(result, "git");
}

function scannerUser() {
  return typeof process.getuid === "function"
    ? `${process.getuid()}:${process.getgid()}`
    : undefined;
}

// An unparseable workflow means the required check is never created, so this
// fails the security gate rather than being noticed in review.
async function lintWorkflows(workspaceDir, containerNames) {
  // Enumerated explicitly and sorted so the invocation is deterministic and no
  // workflow can escape the gate by not being auto-discovered.
  const entries = await readdir(path.join(workspaceDir, ".github", "workflows"));
  const workflowFiles = entries
    .filter((entry) => /\.ya?ml$/.test(entry))
    .sort()
    .map((entry) => `.github/workflows/${entry}`);
  if (workflowFiles.length === 0) {
    throw new DeploymentContractError(
      "No GitHub Actions workflow was found to validate.",
    );
  }

  const containerName = uniqueScannerName("actionlint");
  containerNames.push(containerName);
  const result = await docker(
    createWorkflowLintArguments({
      containerName,
      workspaceDir,
      user: scannerUser(),
      workflowFiles,
    }),
    { allowFailure: true },
  );
  if (result.exitCode !== 0) {
    // Findings are surfaced, unlike every other scanner output here. They are
    // linter diagnostics about workflow files, which are repository content and
    // carry no credentials, and the gate is unactionable without them. Bounded
    // so a runaway linter cannot flood the log.
    const findings = String(result.stdout ?? "")
      .split(/\r?\n/)
      .filter((line) => line.trim().length > 0)
      .slice(0, 20)
      .join("\n")
      .slice(0, 4096);
    throw new DeploymentContractError(
      `A GitHub Actions workflow failed grammar validation.${
        findings.length > 0 ? `\n${findings}` : ""
      }`,
    );
  }

  // Grammar alone does not enforce this repository's security policy — actionlint
  // has no opinion on write scopes, action pinning, or which tools a step may
  // invoke. Every file that parsed cleanly is now converted to real, structured
  // JSON and audited against that policy, which is what closes the class of
  // regex bypass a line-oriented check kept losing to.
  await auditWorkflowPolicy(workspaceDir, workflowFiles, containerNames);
}

async function auditWorkflowPolicy(workspaceDir, workflowFiles, containerNames) {
  const violations = [];
  const parsed = new Map();

  for (const file of workflowFiles) {
    const containerName = uniqueScannerName("yq");
    containerNames.push(containerName);
    const result = await docker(
      createWorkflowJsonArguments({
        containerName,
        workspaceDir,
        workflowFile: file,
        user: scannerUser(),
      }),
      { allowFailure: true },
    );
    if (result.exitCode !== 0) {
      throw new DeploymentContractError(
        `The workflow parser could not convert ${file} to JSON.`,
      );
    }
    let document;
    try {
      document = JSON.parse(result.stdout);
    } catch {
      throw new DeploymentContractError(
        `The workflow parser produced unreadable output for ${file}.`,
      );
    }
    parsed.set(file, document);
    violations.push(
      ...evaluateWorkflowPolicy(document, { fileName: path.basename(file) })
        .violations,
    );
  }

  // The ci.yml-specific contract — the aggregate job shape, its correspondence
  // with this package's own required-gate manifest, and toolchain derivation —
  // only makes sense for the one workflow that carries the `required` check.
  const ciWorkflow = parsed.get(".github/workflows/ci.yml");
  if (ciWorkflow !== undefined) {
    violations.push(...evaluateAggregateJob(ciWorkflow).violations);

    const manifest = JSON.parse(
      await readFile(
        path.join(workspaceDir, ".legivum", "verification", "M0-CI-001.json"),
        "utf8",
      ),
    );
    violations.push(
      ...evaluateManifestCorrespondence(ciWorkflow, manifest).violations,
    );

    const globalJson = JSON.parse(
      await readFile(path.join(workspaceDir, "global.json"), "utf8"),
    );
    const packageManifest = JSON.parse(
      await readFile(path.join(workspaceDir, "package.json"), "utf8"),
    );
    violations.push(
      ...evaluateToolchainDerivation(ciWorkflow, {
        restatedVersions: [
          globalJson.sdk.version,
          packageManifest.engines.node,
          packageManifest.engines.pnpm,
        ],
      }).violations,
    );
  }

  if (violations.length > 0) {
    const findings = violations.slice(0, 20).join("\n").slice(0, 4096);
    throw new DeploymentContractError(
      `A GitHub Actions workflow violates security policy.\n${findings}`,
    );
  }
}

function uniqueScannerName(role) {
  return `legivum-trivy-${role}-${randomBytes(6).toString("hex")}`;
}

// Materializes the deterministic effective workspace that BOTH the image build
// and the repository scan consume: every Git-tracked file still present
// (deletions honored) plus every non-ignored untracked file, at current
// worktree content, with symlinks preserved and ignored/generated/local data
// excluded. Any preparation failure — including an unsupported entry — fails
// closed.
async function prepareEffectiveWorkspace(workspaceDir) {
  const tracked = parseNulSeparated((await git(["ls-files", "-z"])).stdout);
  const deleted = parseNulSeparated(
    (await git(["ls-files", "-z", "--deleted"])).stdout,
  );
  const untracked = parseNulSeparated(
    (await git(["ls-files", "-z", "--others", "--exclude-standard"])).stdout,
  );
  const files = computeEffectiveWorkspaceFiles({ tracked, deleted, untracked });

  for (const relativePath of files) {
    const source = path.join(repositoryRoot, relativePath);
    const destination = path.join(workspaceDir, relativePath);
    await mkdir(path.dirname(destination), { recursive: true });
    const kind = assertSupportedWorkspaceEntry(await lstat(source));
    if (kind === "symlink") {
      await symlink(await readlink(source), destination);
    } else {
      await copyFile(source, destination);
    }
  }
}

// Reads a runner-produced file under a strict size bound. A missing output is a
// tooling failure (never an inferred clean result); the messages are stable and
// leak no absolute path or raw content.
async function readBoundedFile(filePath, missingMessage, maxBytes) {
  let stats;
  try {
    stats = await stat(filePath);
  } catch (error) {
    if (error.code === "ENOENT") {
      throw new DeploymentContractError(missingMessage);
    }
    throw new DeploymentContractError("A scan artifact could not be read.");
  }
  if (stats.size > maxBytes) {
    throw new DeploymentContractError(
      "A scan artifact exceeds its size bound.",
    );
  }
  return readFile(filePath, "utf8");
}

// Writes a single ephemeral canary secret (a random-bodied private key that
// Trivy's secret scanner reliably detects) into the isolated canary mount. The
// value is generated in memory, never printed, and removed with the temporary
// tree on completion.
async function writeCanarySecret(canaryPath) {
  const body = randomBytes(600).toString("base64").replace(/=+$/, "");
  const pem = `-----BEGIN RSA PRIVATE KEY-----\n${body}\n-----END RSA PRIVATE KEY-----\n`;
  await writeFile(canaryPath, pem, { encoding: "utf8", mode: 0o600 });
}

// Streams the vulnerability-DB blob through a SHA-256 hash so its content is
// fingerprinted without ever buffering the (multi-hundred-megabyte) file.
async function hashDatabaseContent(databasePath) {
  const hash = createHash("sha256");
  try {
    await pipeline(createReadStream(databasePath), hash);
  } catch {
    throw new DeploymentContractError(
      "The Trivy database content could not be fingerprinted.",
    );
  }
  return hash.digest("hex");
}

// Runs one scanner invocation inside the digest-pinned container and returns its
// raw result. Exit-code correlation is enforced by the caller against the parsed
// findings; timeouts and spawn failures reject from the bounded subprocess.
async function runScanner(
  { role, cacheDir, outputDir, readOnlyMounts, trivyArguments },
  deadline,
  containerNames,
) {
  const containerName = uniqueScannerName(role);
  containerNames.push(containerName);
  const args = createScannerRunArguments({
    containerName,
    cacheDir,
    outputDir,
    readOnlyMounts,
    user: scannerUser(),
    trivyArguments,
  });
  return docker(args, {
    timeoutMs: deadline.timeoutFor(SCANNER_TIMEOUT_MS),
    allowFailure: true,
  });
}

async function readReport(outputDir, name) {
  const raw = await readBoundedFile(
    path.join(outputDir, name),
    `The ${name} scan produced no report.`,
    MAX_REPORT_BYTES,
  );
  return {
    raw,
    report: parseTrivyReport(raw, { maxBytes: MAX_REPORT_BYTES }),
  };
}

function parseJsonArtifact(raw, label) {
  try {
    const value = JSON.parse(raw);
    if (value === null || typeof value !== "object" || Array.isArray(value)) {
      throw new Error("invalid envelope");
    }
    return value;
  } catch {
    throw new DeploymentContractError(`${label} is not valid JSON.`);
  }
}

async function runProductionDependencyAudit(workspaceDir) {
  const result = await runBoundedProcess(
    "corepack",
    ["pnpm", "audit", "--prod", "--json"],
    { cwd: workspaceDir, timeoutMs: DEPENDENCY_AUDIT_TIMEOUT_MS },
  );
  const audit = normalizePnpmAudit(
    parseJsonArtifact(result.stdout, "The pnpm audit report"),
    DISTRIBUTED_FRONTEND_PACKAGES,
  );
  assertPnpmAuditExit(result.exitCode, audit);
  return audit;
}

async function buildInventoryEvidence({
  workspaceDir,
  repositoryRaw,
  imageRaw,
}) {
  const sourceNames = [
    "Dockerfile",
    "compose.yaml",
    "compose.runtime.yaml",
    "compose.external-db.yaml",
    "apps/web/package.json",
    "NOTICE",
  ];
  let sources;
  try {
    sources = Object.fromEntries(
      await Promise.all(
        sourceNames.map(async (name) => [
          name,
          await readFile(path.join(workspaceDir, name), "utf8"),
        ]),
      ),
    );
  } catch {
    throw new DeploymentContractError(
      "The security inventory source files could not be read.",
    );
  }
  return createSecurityInventory({
    repositoryReport: parseJsonArtifact(
      repositoryRaw,
      "The repository inventory report",
    ),
    imageReport: parseJsonArtifact(imageRaw, "The image inventory report"),
    frontendPackageManifest: parseJsonArtifact(
      sources["apps/web/package.json"],
      "The frontend package manifest",
    ),
    dockerfile: sources.Dockerfile,
    composeSources: sourceNames
      .filter((name) => name.startsWith("compose."))
      .map((name) => ({ name, content: sources[name] })),
    notice: sources.NOTICE,
  });
}

// Downloads a fresh vulnerability database from the pinned official repository,
// copies its metadata into a runner-owned artifact, validates the recorded
// download age (≤ 24h) with our own parser, and fingerprints the DB content.
async function refreshAndValidateDatabase(
  { cacheDir, outputDir },
  deadline,
  containerNames,
) {
  const result = await runScanner(
    {
      role: "db",
      cacheDir,
      outputDir,
      readOnlyMounts: [],
      trivyArguments: createDatabaseDownloadArguments(),
    },
    deadline,
    containerNames,
  );
  assertScanExit("database", result.exitCode, 0);

  const metadataArtifact = path.join(outputDir, DATABASE_METADATA_ARTIFACT);
  try {
    await copyFile(
      path.join(cacheDir, "db", "metadata.json"),
      metadataArtifact,
    );
  } catch {
    throw new DeploymentContractError(
      "The Trivy database metadata was not produced by the download.",
    );
  }
  const raw = await readBoundedFile(
    metadataArtifact,
    "The Trivy database metadata was not produced by the download.",
    MAX_METADATA_BYTES,
  );
  const metadata = parseTrivyDatabaseMetadata(raw, {
    maxBytes: MAX_METADATA_BYTES,
  });
  const validated = validateTrivyDatabaseMetadata(metadata);
  const sha256 = await hashDatabaseContent(
    path.join(cacheDir, "db", "trivy.db"),
  );
  return { ...validated, sha256 };
}

// Stages the safe generated evidence into a private `.staging-*` directory
// (NOT the final location). Its summary is explicitly `status: "staged"`, never
// passed, so a staging directory that survives a discard failure can never be
// mistaken for a passed artifact. The staging path and summary are registered
// via `onStaging` the moment the directory is created, so a later failure can
// still discard a partial stage. The canary report and raw metadata are never
// persisted.
async function stageEvidence({
  outputDir,
  summary,
  evidence,
  inventory,
  dependencyAudit,
  onStaging,
}) {
  await mkdir(securityArtifactRoot, { recursive: true });
  const runId = `${new Date().toISOString().replace(/[:.]/g, "-")}-p${process.pid}-r${randomBytes(8).toString("hex")}`;
  const stagingDir = path.join(
    securityArtifactRoot,
    `.staging-${randomBytes(6).toString("hex")}`,
  );
  await mkdir(stagingDir, { recursive: true });
  onStaging(stagingDir, runId, summary);

  for (const name of [
    REPOSITORY_REPORT_NAME,
    IMAGE_FIXED_REPORT_NAME,
    IMAGE_ALL_REPORT_NAME,
  ]) {
    await copyFile(path.join(outputDir, name), path.join(stagingDir, name));
  }
  await writeFile(
    path.join(stagingDir, "summary.json"),
    `${JSON.stringify(stagedSummary(summary), null, 2)}\n`,
  );
  await writeFile(
    path.join(stagingDir, "database.json"),
    `${JSON.stringify(evidence, null, 2)}\n`,
  );
  await writeFile(
    path.join(stagingDir, "inventory.json"),
    `${JSON.stringify(inventory, null, 2)}\n`,
  );
  await writeFile(
    path.join(stagingDir, "dependency-audit.json"),
    `${JSON.stringify(dependencyAudit, null, 2)}\n`,
  );
}

// Publishes the final passed artifact only after cleanup succeeds. The intended
// repository-relative identifier is validated by the coordinator before this
// function can reveal the directory, so finalization never supplies or changes
// the identifier after performing a side effect.
async function finalizeStaging(
  stagingDir,
  artifactIdentifier,
  summary,
  passedSummaryPath,
  ownership,
) {
  const finalDir = path.join(repositoryRoot, ...artifactIdentifier.split("/"));
  await finalizeStagedEvidence({
    stagingDir,
    finalDir,
    summary,
    passedSummaryPath,
    onCandidateOwned: () => {
      ownership.ownsCandidate = true;
    },
    onFinalOwned: () => {
      ownership.ownsFinal = true;
    },
    onCandidateConsumed: () => {
      ownership.ownsCandidate = false;
    },
  });
}

// Removes every unpublished location independently. During finalization the
// directory may already have moved from staging to its intended final path; both
// locations remain cleanup targets until finalization has fully succeeded.
async function discardUnpublishedEvidence(staging) {
  const failures = [];
  const candidates = [
    ...new Set(
      selectUnpublishedEvidencePaths({
        stagingDir: staging.dir,
        finalDir: staging.finalDir,
        ownsFinal: staging.ownsFinal,
        candidatePath: staging.candidatePath,
        ownsCandidate: staging.ownsCandidate,
      }),
    ),
  ];
  for (const candidate of candidates) {
    try {
      await rm(candidate, { recursive: true, force: true });
    } catch (error) {
      failures.push(error);
    }
  }
  staging.dir = null;
  staging.finalDir = null;
  staging.candidatePath = null;
  staging.ownsFinal = false;
  staging.ownsCandidate = false;
  const aggregate = aggregateSanitizedFailures(failures);
  if (aggregate) {
    throw aggregate;
  }
}

// Builds the image from the effective workspace, saves it, refreshes the DB,
// runs the four scans with exit correlation, gates the findings, and stages the
// safe evidence. Returns the sanitized summary. It never finalizes the evidence
// — that happens only after cleanup succeeds.
async function scanToStaging(tag, root, containerNames, onStaging) {
  const cacheDir = path.join(root, "cache");
  const outputDir = path.join(root, "output");
  const imageDir = path.join(root, "image");
  const workspaceDir = path.join(root, "workspace");
  const canaryDir = path.join(root, "canary");
  await Promise.all(
    [cacheDir, outputDir, imageDir, workspaceDir, canaryDir].map((directory) =>
      mkdir(directory, { recursive: true }),
    ),
  );

  const imageTar = path.join(imageDir, "legivum.tar");
  const canaryPath = path.join(canaryDir, "id_rsa");

  // One deterministic effective workspace feeds BOTH the build and the scan.
  await prepareEffectiveWorkspace(workspaceDir);
  await assertRequiredRepositoryPaths(workspaceDir, [
    "Dockerfile",
    ".dockerignore",
    ".github/workflows/ci.yml",
  ]);
  await lintWorkflows(workspaceDir, containerNames);
  await docker(createImageBuildArguments({ contextPath: ".", tag }), {
    timeoutMs: BUILD_TIMEOUT_MS,
    cwd: workspaceDir,
  });

  // Save the built image to a temporary tar and scan it via `--input`; the
  // Docker socket is never mounted into the scanner.
  await docker(["image", "save", tag, "--output", imageTar], {
    timeoutMs: IMAGE_SAVE_TIMEOUT_MS,
  });
  await writeCanarySecret(canaryPath);

  const deadline = Deadline.after(SCAN_PHASE_BUDGET_MS);
  const scanStartedAt = new Date().toISOString();

  const database = await refreshAndValidateDatabase(
    { cacheDir, outputDir },
    deadline,
    containerNames,
  );

  const repositoryResult = await runScanner(
    {
      role: "repo",
      cacheDir,
      outputDir,
      readOnlyMounts: [
        { hostPath: workspaceDir, containerPath: SCAN_WORKSPACE_MOUNT },
      ],
      trivyArguments: createRepositoryScanArguments(),
    },
    deadline,
    containerNames,
  );
  const { raw: repositoryRaw, report: repository } = await readReport(
    outputDir,
    REPOSITORY_REPORT_NAME,
  );
  const repositoryFindings = countRepositoryFindings(repository);
  assertScanExit(
    "repository",
    repositoryResult.exitCode,
    repositoryFindings.secrets + repositoryFindings.misconfigurations > 0
      ? 1
      : 0,
  );

  const imageMount = [
    { hostPath: imageTar, containerPath: SCAN_IMAGE_TAR_MOUNT },
  ];
  const imageFixedResult = await runScanner(
    {
      role: "image-fixed",
      cacheDir,
      outputDir,
      readOnlyMounts: imageMount,
      trivyArguments: createImageFixedScanArguments(),
    },
    deadline,
    containerNames,
  );
  const { report: imageFixed } = await readReport(
    outputDir,
    IMAGE_FIXED_REPORT_NAME,
  );
  assertScanExit(
    "image-fixed",
    imageFixedResult.exitCode,
    countHighCriticalVulnerabilities(imageFixed) > 0 ? 1 : 0,
  );

  const imageAllResult = await runScanner(
    {
      role: "image-all",
      cacheDir,
      outputDir,
      readOnlyMounts: imageMount,
      trivyArguments: createImageAllScanArguments(),
    },
    deadline,
    containerNames,
  );
  const { raw: imageAllRaw, report: imageAll } = await readReport(
    outputDir,
    IMAGE_ALL_REPORT_NAME,
  );
  assertScanExit("image-all", imageAllResult.exitCode, 0);

  const canaryResult = await runScanner(
    {
      role: "canary",
      cacheDir,
      outputDir,
      readOnlyMounts: [
        { hostPath: canaryDir, containerPath: SCAN_CANARY_MOUNT },
      ],
      trivyArguments: createCanaryScanArguments(),
    },
    deadline,
    containerNames,
  );
  const { report: canary } = await readReport(outputDir, CANARY_REPORT_NAME);
  assertScanExit("canary", canaryResult.exitCode, 0);

  if (deadline.expired()) {
    throw new DeploymentContractError("The security scan deadline elapsed.");
  }

  const { assertions, summary } = evaluateSecurityFindings({
    repository,
    imageFixed,
    imageAll,
  });
  // Complete the child process before inventory validation can fail. Running
  // these concurrently would let cleanup race a still-active pnpm process.
  const dependencyAudit = await runProductionDependencyAudit(workspaceDir);
  const inventory = await buildInventoryEvidence({
    workspaceDir,
    repositoryRaw,
    imageRaw: imageAllRaw,
  });

  completeScenarioRun([
    { name: "trivy-database-was-refreshed-within-24h", passed: true },
    ...assertions,
    {
      name: "secret-scanner-detects-the-canary",
      passed: reportHasSecretFinding(canary),
    },
    { name: "dependency-inventory-is-complete", passed: true },
    { name: "notice-covers-distributed-dependencies", passed: true },
    {
      name: "production-dependency-audit-has-no-high-critical",
      passed:
        dependencyAudit.counts.high === 0 &&
        dependencyAudit.counts.critical === 0,
    },
  ]);

  const evidence = buildDatabaseEvidence({
    scannerImage: TRIVY_IMAGE,
    databaseSource: TRIVY_DB_REPOSITORY,
    databaseSha256: database.sha256,
    downloadedAt: database.downloadedAt,
    databaseAgeMs: database.ageMs,
    scanStartedAt,
    scanCompletedAt: new Date().toISOString(),
  });
  const fullSummary = {
    ...summary,
    databaseAgeMs: database.ageMs,
    dependencyAuditHigh: dependencyAudit.counts.high,
    dependencyAuditCritical: dependencyAudit.counts.critical,
    inventoryComponents: inventory.components.length,
  };
  await stageEvidence({
    outputDir,
    summary: fullSummary,
    evidence,
    inventory,
    dependencyAudit,
    onStaging,
  });
  return fullSummary;
}

// Attempts every cleanup step — leftover scanner containers, the built image,
// and the temporary tree — regardless of individual failures, and aggregates the
// sanitized failures into one error. A `--rm` container/image that is already
// gone is not a failure; an actual removal failure is.
async function cleanupScan(tag, root, containerNames) {
  const failures = [];
  for (const name of containerNames) {
    try {
      const removal = await docker(["rm", "--force", name], {
        allowFailure: true,
      });
      if (
        removal.exitCode !== 0 &&
        !removal.stderr.includes("No such container")
      ) {
        failures.push(summarizeProcessResult("rm", removal));
      }
    } catch (error) {
      failures.push(safeFailureMessage(error));
    }
  }
  try {
    const removal = await docker(["image", "rm", "--force", tag], {
      allowFailure: true,
    });
    if (removal.exitCode !== 0 && !removal.stderr.includes("No such image")) {
      failures.push(summarizeProcessResult("image", removal));
    }
  } catch (error) {
    failures.push(safeFailureMessage(error));
  }
  try {
    await rm(root, { recursive: true, force: true });
  } catch {
    failures.push("The temporary security workspace could not be removed.");
  }
  if (failures.length > 0) {
    throw new DeploymentContractError(
      `Security scan cleanup did not fully succeed (${failures.join("; ")}).`,
    );
  }
}

async function run() {
  await assertRequiredRepositoryPaths(repositoryRoot, [
    "Dockerfile",
    ".dockerignore",
  ]);

  const tag = `legivum-security:${randomBytes(6).toString("hex")}`;
  const root = await mkdtemp(path.join(tmpdir(), "legivum-security-"));
  const containerNames = [];
  const staging = {
    dir: null,
    finalDir: null,
    candidatePath: null,
    ownsFinal: false,
    ownsCandidate: false,
    runId: null,
    summary: null,
  };

  const { artifact, summary } = await coordinateSecurityRun({
    scanToStaging: () =>
      scanToStaging(
        tag,
        root,
        containerNames,
        (dir, runId, stagedSummaryData) => {
          staging.dir = dir;
          staging.runId = runId;
          staging.summary = stagedSummaryData;
        },
      ),
    cleanup: () => cleanupScan(tag, root, containerNames),
    getArtifactIdentifier: () =>
      path.posix.join("artifacts", "security", staging.runId),
    finalize: async (artifactIdentifier) => {
      staging.finalDir = path.join(
        repositoryRoot,
        ...artifactIdentifier.split("/"),
      );
      staging.candidatePath = path.join(
        repositoryRoot,
        "artifacts",
        `.security-summary-${randomBytes(12).toString("hex")}.tmp`,
      );
      await finalizeStaging(
        staging.dir,
        artifactIdentifier,
        staging.summary,
        staging.candidatePath,
        staging,
      );
      staging.dir = null;
      staging.finalDir = null;
      staging.candidatePath = null;
      staging.ownsFinal = false;
      staging.ownsCandidate = false;
    },
    discardStaging: () => discardUnpublishedEvidence(staging),
    hasStaging: () =>
      staging.dir !== null || staging.ownsFinal || staging.ownsCandidate,
  });

  process.stdout.write(
    `${JSON.stringify({ artifact, ...summary, status: "passed" })}\n`,
  );
}

try {
  await run();
} catch (error) {
  const message =
    error instanceof DeploymentContractError
      ? error.message
      : "Deployment security scan failed unexpectedly.";
  process.stderr.write(`${message}\n`);
  process.exitCode = 1;
}
