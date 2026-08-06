import { randomBytes } from "node:crypto";

import { DeploymentContractError } from "./contract.mjs";

const CONTEXT_PATTERN = /^[a-z0-9-]+$/i;
// A registered secret value is bounded so a runaway capture (e.g. a whole log
// mistaken for a token) cannot be silently accepted as a canary.
const MAX_REGISTERED_SECRET_LENGTH = 8 * 1024;

// A per-scenario registry of random secret canaries. Every credential a
// scenario generates or uses (database password, wrong migrator client
// password, …) is minted here so a single end-of-scenario scan can prove no
// registered value surfaced in rendered config, compose logs, or inspect
// output. Canary values, labels, and paths are never printed.
export function createSecretRegistry() {
  const canaries = new Map();

  function detect(disclosure) {
    if (typeof disclosure !== "string") {
      throw new DeploymentContractError(
        "A disclosure string is required for canary scanning.",
      );
    }
    for (const value of canaries.values()) {
      if (disclosure.includes(value)) {
        return true;
      }
    }
    return false;
  }

  return {
    // Mints a fresh random canary under a unique, non-secret label.
    mint(label) {
      if (typeof label !== "string" || label.length === 0) {
        throw new DeploymentContractError("A secret canary label is required.");
      }
      if (canaries.has(label)) {
        throw new DeploymentContractError(
          "A secret canary label must be unique.",
        );
      }
      const value = `legivum-canary-${randomBytes(24).toString("hex")}`;
      canaries.set(label, value);
      return value;
    },

    // Registers a secret that the scenario did not mint but obtained at runtime
    // (a generated setup credential/token, a first-admin password, a session
    // cookie value, a CSRF token) so the same end-of-scenario scan proves it did
    // not leak. Validated and bounded: the label must be unique and path-safe,
    // and the value a non-empty string within the capture bound. The value is
    // never echoed in any thrown message.
    register(label, value) {
      if (typeof label !== "string" || label.length === 0) {
        throw new DeploymentContractError("A secret canary label is required.");
      }
      if (!CONTEXT_PATTERN.test(label)) {
        throw new DeploymentContractError(
          "A secret canary label must be path-safe.",
        );
      }
      if (canaries.has(label)) {
        throw new DeploymentContractError(
          "A secret canary label must be unique.",
        );
      }
      if (typeof value !== "string" || value.length === 0) {
        throw new DeploymentContractError(
          "A registered secret value is required.",
        );
      }
      if (value.length > MAX_REGISTERED_SECRET_LENGTH) {
        throw new DeploymentContractError(
          "A registered secret value exceeds its bound.",
        );
      }
      canaries.set(label, value);
      return value;
    },

    get size() {
      return canaries.size;
    },

    values() {
      return [...canaries.values()];
    },

    detect,

    // Scans a combined disclosure for every registered canary. Fails when a
    // scenario registered nothing (so an empty scan can never pass) or when any
    // canary leaked; the thrown message carries only a sanitized context token.
    assertNotDisclosed(disclosure, context) {
      if (canaries.size === 0) {
        throw new DeploymentContractError(
          "No secret canaries were registered to scan.",
        );
      }
      if (detect(disclosure)) {
        const safeContext =
          typeof context === "string" && CONTEXT_PATTERN.test(context)
            ? context
            : "deployment";
        throw new DeploymentContractError(
          `A registered secret canary leaked into the ${safeContext} artifact.`,
        );
      }
      return { scanned: canaries.size };
    },
  };
}
