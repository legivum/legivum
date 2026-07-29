import { spawn } from "node:child_process";
import {
  cp,
  mkdir,
  mkdtemp,
  readFile,
  readdir,
  rm,
  stat,
} from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";
import { processInvocation } from "./legivum.mjs";

const scriptDirectory = path.dirname(fileURLToPath(import.meta.url));
const repositoryRoot = path.resolve(scriptDirectory, "..");
const hostProject = path.join(
  repositoryRoot,
  "src",
  "Legivum.Host",
  "Legivum.Host.csproj",
);
const trackedContract = path.join(
  repositoryRoot,
  "contracts",
  "openapi",
  "v1.json",
);
const trackedClient = path.join(
  repositoryRoot,
  "apps",
  "web",
  "src",
  "shared",
  "api",
  "generated",
);

export function parseArguments(arguments_) {
  if (arguments_.length === 0) {
    return { check: false };
  }
  if (arguments_.length === 1 && arguments_[0] === "--check") {
    return { check: true };
  }
  throw new Error("Usage: generate-api-contract.mjs [--check]");
}

async function runProcess(executable, arguments_, options = {}) {
  const invocation = processInvocation(executable, arguments_);

  await new Promise((resolve, reject) => {
    const child = spawn(invocation.executable, invocation.arguments, {
      cwd: repositoryRoot,
      env: options.env ?? process.env,
      shell: false,
      stdio: "inherit",
    });

    child.once("error", reject);
    child.once("exit", (code, signal) => {
      if (code === 0) {
        resolve();
        return;
      }

      reject(
        new Error(
          signal === null
            ? `${executable} exited with code ${code ?? "unknown"}.`
            : `${executable} terminated by signal ${signal}.`,
        ),
      );
    });
  });
}

async function collectFiles(root, relativeDirectory = "") {
  const directory = path.join(root, relativeDirectory);
  const entries = await readdir(directory, { withFileTypes: true });
  const files = new Map();

  for (const entry of entries.sort((left, right) =>
    left.name.localeCompare(right.name),
  )) {
    const relativePath = path.join(relativeDirectory, entry.name);
    if (entry.isDirectory()) {
      const nestedFiles = await collectFiles(root, relativePath);
      for (const [nestedPath, contents] of nestedFiles) {
        files.set(nestedPath, contents);
      }
    } else if (entry.isFile()) {
      files.set(relativePath, await readFile(path.join(root, relativePath)));
    } else {
      throw new Error(`Unsupported generated entry: ${relativePath}`);
    }
  }

  return files;
}

export async function compareFile(expectedPath, actualPath, label) {
  let expected;
  let actual;
  try {
    [expected, actual] = await Promise.all([
      readFile(expectedPath),
      readFile(actualPath),
    ]);
  } catch {
    return [`${label} is missing.`];
  }

  return expected.equals(actual) ? [] : [`${label} differs.`];
}

export async function compareDirectories(expectedRoot, actualRoot, label) {
  try {
    const [expectedState, actualState] = await Promise.all([
      stat(expectedRoot),
      stat(actualRoot),
    ]);
    if (!expectedState.isDirectory() || !actualState.isDirectory()) {
      return [`${label} is not a directory.`];
    }
  } catch {
    return [`${label} is missing.`];
  }

  const [expectedFiles, actualFiles] = await Promise.all([
    collectFiles(expectedRoot),
    collectFiles(actualRoot),
  ]);
  const paths = [
    ...new Set([...expectedFiles.keys(), ...actualFiles.keys()]),
  ].sort((left, right) => left.localeCompare(right));

  return paths.flatMap((relativePath) => {
    const expected = expectedFiles.get(relativePath);
    const actual = actualFiles.get(relativePath);
    if (expected === undefined) {
      return [`${label}/${relativePath} is missing from tracked output.`];
    }
    if (actual === undefined) {
      return [`${label}/${relativePath} is stale in tracked output.`];
    }
    return expected.equals(actual) ? [] : [`${label}/${relativePath} differs.`];
  });
}

async function generateInto(temporaryRoot) {
  const contractDirectory = path.join(temporaryRoot, "openapi");
  const clientDirectory = path.join(temporaryRoot, "client");
  await Promise.all([
    mkdir(contractDirectory, { recursive: true }),
    mkdir(clientDirectory, { recursive: true }),
  ]);

  await runProcess(
    "dotnet",
    [
      "build",
      hostProject,
      "--configuration",
      "Release",
      "--no-incremental",
      "--no-restore",
      "-p:OpenApiGenerateDocuments=true",
      `-p:OpenApiDocumentsDirectory=${contractDirectory}`,
      "-p:OpenApiGenerateDocumentsOptions=--document-name v1 --file-name v1 --openapi-version OpenApi3_1",
    ],
    {
      env: {
        ...process.env,
        ConnectionStrings__Database:
          "Host=127.0.0.1;Database=legivum_contract_generation",
      },
    },
  );

  const generatedContract = path.join(contractDirectory, "v1.json");
  const generatedSchema = path.join(clientDirectory, "schema.d.ts");
  await runProcess("corepack", [
    "pnpm",
    "--filter",
    "@legivum/web",
    "exec",
    "openapi-typescript",
    generatedContract,
    "--output",
    generatedSchema,
  ]);
  await runProcess("corepack", [
    "pnpm",
    "--filter",
    "@legivum/web",
    "exec",
    "prettier",
    "--write",
    "--log-level",
    "warn",
    generatedContract,
    clientDirectory,
  ]);

  return { generatedContract, clientDirectory };
}

async function updateTrackedOutput(generatedContract, clientDirectory) {
  await mkdir(path.dirname(trackedContract), { recursive: true });
  await cp(generatedContract, trackedContract);
  await rm(trackedClient, { force: true, recursive: true });
  await cp(clientDirectory, trackedClient, { recursive: true });
  console.log(
    "Updated contracts/openapi/v1.json and the generated web client.",
  );
}

async function checkTrackedOutput(generatedContract, clientDirectory) {
  const differences = [
    ...(await compareFile(
      trackedContract,
      generatedContract,
      "contracts/openapi/v1.json",
    )),
    ...(await compareDirectories(
      trackedClient,
      clientDirectory,
      "apps/web/src/shared/api/generated",
    )),
  ];

  if (differences.length > 0) {
    for (const difference of differences) {
      console.error(`API contract drift: ${difference}`);
    }
    console.error("Run `corepack pnpm generate:api` and commit the output.");
    process.exitCode = 1;
    return;
  }

  console.log("API contract and generated client are current.");
}

async function main() {
  const { check } = parseArguments(process.argv.slice(2));
  const temporaryRoot = await mkdtemp(
    path.join(os.tmpdir(), "legivum-api-contract-"),
  );

  try {
    const { generatedContract, clientDirectory } =
      await generateInto(temporaryRoot);
    if (check) {
      await checkTrackedOutput(generatedContract, clientDirectory);
    } else {
      await updateTrackedOutput(generatedContract, clientDirectory);
    }
  } finally {
    await rm(temporaryRoot, { force: true, recursive: true });
  }
}

function isMainModule() {
  if (process.argv[1] === undefined) {
    return false;
  }
  return pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url;
}

if (isMainModule()) {
  try {
    await main();
  } catch (error) {
    console.error(
      error instanceof Error
        ? error.message
        : "API contract generation failed.",
    );
    process.exitCode = 1;
  }
}
