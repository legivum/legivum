import {
  DeploymentContractError,
  requireProcessSuccess,
} from "./contract.mjs";

// Pure parsers for the real Compose stack smoke. Each turns a single Docker CLI
// output into a small, asserted value so the orchestration in
// `deployment-smoke.mjs` stays free of ad-hoc string handling.

function parseSingleInspection(raw) {
  if (typeof raw !== "string") {
    throw new DeploymentContractError(
      "A container inspection string is required.",
    );
  }
  let parsed;
  try {
    parsed = JSON.parse(raw);
  } catch {
    throw new DeploymentContractError(
      "Container inspection output is not JSON.",
    );
  }
  if (!Array.isArray(parsed) || parsed.length !== 1) {
    throw new DeploymentContractError(
      "Container inspection must describe exactly one container.",
    );
  }
  return parsed[0];
}

export function parseHealthStatus(raw) {
  const state = parseSingleInspection(raw)?.State ?? {};
  const health = state.Health;
  const hasHealthcheck =
    health !== null && typeof health === "object" &&
    typeof health.Status === "string";
  return {
    hasHealthcheck,
    status: hasHealthcheck ? health.Status : null,
    running: state.Status === "running",
  };
}

export function parseHostPortBindings(raw) {
  const ports = parseSingleInspection(raw)?.NetworkSettings?.Ports ?? {};
  const bindings = [];
  for (const value of Object.values(ports)) {
    if (!Array.isArray(value)) {
      continue;
    }
    for (const binding of value) {
      if (binding !== null && typeof binding === "object") {
        bindings.push({
          hostIp: String(binding.HostIp ?? ""),
          hostPort: String(binding.HostPort ?? ""),
        });
      }
    }
  }
  return bindings;
}

export function parseMigrationHistoryCount(raw) {
  if (typeof raw !== "string" || raw.trim().length === 0) {
    throw new DeploymentContractError(
      "A migration history count row is required.",
    );
  }
  const trimmed = raw.trim();
  if (!/^\d+$/.test(trimmed)) {
    throw new DeploymentContractError(
      "The migration history count is not a plain integer.",
    );
  }
  return Number.parseInt(trimmed, 10);
}

export function parseServiceContainerId(result) {
  const output = requireProcessSuccess(result, "compose").stdout;
  return (
    output
      .trim()
      .split(/\r?\n/)
      .filter(Boolean)
      .at(-1) ?? ""
  );
}
