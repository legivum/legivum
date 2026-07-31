import path from "node:path";
import { fileURLToPath } from "node:url";

import {
  DeploymentContractError,
  assertRequiredRepositoryPaths,
  completeScenarioRun,
} from "./contract.mjs";

const scriptDirectory = path.dirname(fileURLToPath(import.meta.url));
const repositoryRoot = path.resolve(scriptDirectory, "../..");

try {
  await assertRequiredRepositoryPaths(repositoryRoot, [
    "Dockerfile",
    "compose.yaml",
  ]);
  completeScenarioRun([]);
} catch (error) {
  const message =
    error instanceof DeploymentContractError
      ? error.message
      : "Deployment smoke failed unexpectedly.";
  process.stderr.write(`${message}\n`);
  process.exitCode = 1;
}
