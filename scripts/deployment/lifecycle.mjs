import { DeploymentContractError } from "./contract.mjs";

// Pure parsing and bounded-HTTP helpers for the real first-administrator
// lifecycle smoke. Everything here is deterministic and unit-tested; none of it
// prints, logs, or persists the secret material it handles (setup credential,
// session cookie value, CSRF token). Callers register those values as canaries
// and keep them in process memory only.

const MAX_SETUP_LINK_BYTES = 8 * 1024;
const MAX_SET_COOKIE_BYTES = 8 * 1024;
const MAX_HTTP_BODY_BYTES = 64 * 1024;
// 32-byte base64url token → 43 unpadded characters, carried as `v<version>.…`.
const SETUP_CREDENTIAL_PATTERN = /^v[0-9]+\.[A-Za-z0-9_-]{43}$/;
const COOKIE_NAME_PATTERN = /^[A-Za-z0-9!#$%&'*+._-]+$/;

// Parses the single line the admin `setup-link` command prints. It never
// returns or throws the raw link; on any shape mismatch it raises a stable,
// sanitized error. The returned `credential` and `fragment` are secret and must
// be registered as canaries by the caller before use.
export function parseSetupLink(stdout, { origin } = {}) {
  if (typeof stdout !== "string") {
    throw new DeploymentContractError(
      "The setup-link output must be a string.",
    );
  }
  if (Buffer.byteLength(stdout, "utf8") > MAX_SETUP_LINK_BYTES) {
    throw new DeploymentContractError(
      "The setup-link output exceeded its byte budget.",
    );
  }
  if (typeof origin !== "string" || origin.length === 0) {
    throw new DeploymentContractError(
      "A canonical origin is required to parse the setup link.",
    );
  }

  const line = stdout.endsWith("\r\n")
    ? stdout.slice(0, -2)
    : stdout.endsWith("\n")
      ? stdout.slice(0, -1)
      : stdout;
  if (line.length === 0 || /[\r\n]/.test(line) || line.trim() !== line) {
    throw new DeploymentContractError(
      "The setup-link output must be exactly one link line.",
    );
  }

  let url;
  try {
    url = new URL(line);
  } catch {
    throw new DeploymentContractError("The setup link is not a valid URL.");
  }

  if (url.origin !== origin) {
    throw new DeploymentContractError(
      "The setup link origin does not match LEGIVUM_ORIGIN.",
    );
  }
  if (url.pathname !== "/setup") {
    throw new DeploymentContractError(
      "The setup link path is not the /setup shell.",
    );
  }
  if (url.search.length > 0) {
    throw new DeploymentContractError(
      "The setup link must not carry a query string.",
    );
  }
  if (!url.hash.startsWith("#token=")) {
    throw new DeploymentContractError(
      "The setup link fragment does not carry the token.",
    );
  }

  const fragment = url.hash.slice(1);
  const credential = fragment.slice("token=".length);
  if (!SETUP_CREDENTIAL_PATTERN.test(credential)) {
    throw new DeploymentContractError("The setup credential shape is invalid.");
  }

  return { setupUrl: `${origin}/setup`, fragment, credential };
}

// Parses an array of raw `Set-Cookie` header strings into a name→value map.
// Adversarial-robust: it rejects oversize, newline-injected, malformed, padded,
// and duplicate assignments. Ambiguous input fails closed; values are never
// logged.
export function parseSetCookies(setCookieHeaders) {
  if (!Array.isArray(setCookieHeaders)) {
    throw new DeploymentContractError(
      "Set-Cookie headers must be provided as an array.",
    );
  }
  const cookies = new Map();
  for (const header of setCookieHeaders) {
    if (typeof header !== "string") {
      throw new DeploymentContractError(
        "A Set-Cookie header must be a string.",
      );
    }
    if (Buffer.byteLength(header, "utf8") > MAX_SET_COOKIE_BYTES) {
      throw new DeploymentContractError(
        "A Set-Cookie header exceeded its byte budget.",
      );
    }
    if (/[\r\n]/.test(header)) {
      throw new DeploymentContractError(
        "A Set-Cookie header must not contain a line break.",
      );
    }
    const firstSegment = header.split(";", 1)[0];
    const separator = firstSegment.indexOf("=");
    if (separator <= 0) {
      throw new DeploymentContractError("A Set-Cookie header is malformed.");
    }
    const name = firstSegment.slice(0, separator);
    const value = firstSegment.slice(separator + 1);
    if (
      !COOKIE_NAME_PATTERN.test(name) ||
      value.length === 0 ||
      value.trim() !== value ||
      /[;,\s]/.test(value)
    ) {
      throw new DeploymentContractError("A Set-Cookie header is malformed.");
    }
    if (cookies.has(name)) {
      throw new DeploymentContractError(
        "A Set-Cookie header name must be unique.",
      );
    }
    cookies.set(name, value);
  }
  return cookies;
}

// Reads a required cookie value from a parsed map. The thrown error names only
// the (non-secret) cookie name, never the value.
export function selectCookie(cookies, name) {
  if (!(cookies instanceof Map)) {
    throw new DeploymentContractError("A parsed cookie map is required.");
  }
  if (typeof name !== "string" || !COOKIE_NAME_PATTERN.test(name)) {
    throw new DeploymentContractError("A valid cookie name is required.");
  }
  const value = cookies.get(name);
  if (typeof value !== "string" || value.length === 0) {
    throw new DeploymentContractError(
      `A required cookie was not present: ${name}`,
    );
  }
  return value;
}

// Builds a `Cookie` request header from name→value entries. It refuses a name or
// value that would break the header grammar (a separator or line break) so a
// malformed value can never be smuggled into the request.
export function formatCookieHeader(entries) {
  const pairs = entries instanceof Map ? [...entries.entries()] : entries;
  if (!Array.isArray(pairs) || pairs.length === 0) {
    throw new DeploymentContractError(
      "At least one cookie is required to build a Cookie header.",
    );
  }
  return pairs
    .map(([name, value]) => {
      if (
        typeof name !== "string" ||
        !COOKIE_NAME_PATTERN.test(name) ||
        typeof value !== "string" ||
        /[;,\s]/.test(value)
      ) {
        throw new DeploymentContractError("A cookie pair is malformed.");
      }
      return `${name}=${value}`;
    })
    .join("; ");
}

// Decodes a bounded JSON body, failing closed (and sanitized) on invalid JSON.
export function decodeJsonBody(text) {
  if (typeof text !== "string") {
    throw new DeploymentContractError("An HTTP JSON body must be a string.");
  }
  try {
    return JSON.parse(text);
  } catch {
    throw new DeploymentContractError(
      "An HTTP response body was not valid JSON.",
    );
  }
}

async function readBoundedBody(response, maxBytes) {
  if (response.body === null || response.body === undefined) {
    return "";
  }
  if (typeof response.body.getReader !== "function") {
    throw new DeploymentContractError("An HTTP response body is unreadable.");
  }

  const reader = response.body.getReader();
  const decoder = new TextDecoder();
  const chunks = [];
  let receivedBytes = 0;
  try {
    while (true) {
      const { done, value } = await reader.read();
      if (done) {
        break;
      }
      if (!(value instanceof Uint8Array)) {
        throw new DeploymentContractError(
          "An HTTP response body is unreadable.",
        );
      }
      receivedBytes += value.byteLength;
      if (receivedBytes > maxBytes) {
        await reader.cancel().catch(() => {});
        throw new DeploymentContractError(
          "An HTTP response exceeded its byte budget.",
        );
      }
      chunks.push(decoder.decode(value, { stream: true }));
    }
    chunks.push(decoder.decode());
    return chunks.join("");
  } finally {
    reader.releaseLock();
  }
}

// Performs one strict, bounded HTTP request. It enforces a positive timeout,
// caps the response body (both the declared Content-Length and the actual
// bytes), and returns the parsed Set-Cookie list without logging anything. The
// fetch implementation and signal factory are injectable for unit tests.
export async function sendHttp({
  url,
  method = "GET",
  headers = {},
  body,
  timeoutMs,
  maxBytes = MAX_HTTP_BODY_BYTES,
  fetchImpl = fetch,
  createSignal = (ms) => AbortSignal.timeout(ms),
} = {}) {
  if (typeof url !== "string" && !(url instanceof URL)) {
    throw new DeploymentContractError("A request URL is required.");
  }
  if (!Number.isSafeInteger(timeoutMs) || timeoutMs <= 0) {
    throw new DeploymentContractError("A positive HTTP timeout is required.");
  }
  if (!Number.isSafeInteger(maxBytes) || maxBytes <= 0) {
    throw new DeploymentContractError("A positive body budget is required.");
  }

  const init = { method, headers, signal: createSignal(timeoutMs) };
  if (body !== undefined) {
    init.body = body;
  }
  const response = await fetchImpl(url, init);

  const declared = response.headers.get("content-length");
  if (declared !== null) {
    if (!/^(0|[1-9][0-9]*)$/.test(declared)) {
      throw new DeploymentContractError(
        "An HTTP response declared an invalid byte length.",
      );
    }
    const declaredBytes = Number(declared);
    if (!Number.isSafeInteger(declaredBytes) || declaredBytes > maxBytes) {
      throw new DeploymentContractError(
        "An HTTP response exceeded its byte budget.",
      );
    }
  }
  const text = await readBoundedBody(response, maxBytes);

  const setCookies =
    typeof response.headers.getSetCookie === "function"
      ? response.headers.getSetCookie()
      : [];
  return {
    status: response.status,
    contentType: response.headers.get("content-type") ?? "",
    setCookies,
    text,
  };
}
