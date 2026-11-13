import { randomUUID } from "node:crypto";

import { DeploymentContractError } from "../deployment/contract.mjs";
import {
  decodeJsonBody,
  formatCookieHeader,
  parseSetCookies,
  sendHttp,
} from "../deployment/lifecycle.mjs";

const username = "RecoveryApiOwner";
const png = Buffer.from(
  "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAEUlEQVR4nGMIyQ78D8IMMAYARmAIPVbe30oAAAAASUVORK5CYII=",
  "base64",
);

async function request(
  baseUrl,
  route,
  { method = "GET", status = 200, json, body, headers = {} } = {},
) {
  const response = await sendHttp({
    url: `${baseUrl}${route}`,
    method,
    headers:
      json === undefined
        ? headers
        : { ...headers, "Content-Type": "application/json" },
    body: json === undefined ? body : JSON.stringify(json),
    timeoutMs: 15_000,
  });
  if (response.status !== status) {
    throw new DeploymentContractError(
      `Recovery API ${method} ${route} returned ${response.status}, expected ${status}.`,
    );
  }
  return response;
}

function authMaterial(response, registry, label) {
  const body = decodeJsonBody(response.text);
  if (typeof body.csrfToken !== "string" || body.csrfToken.length === 0) {
    throw new DeploymentContractError(
      "Recovery authentication returned no CSRF token.",
    );
  }
  const cookies = parseSetCookies(response.setCookies);
  if (cookies.size === 0)
    throw new DeploymentContractError(
      "Recovery authentication returned no cookies.",
    );
  let index = 0;
  for (const value of cookies.values())
    registry.register(`${label}-cookie-${index++}`, value);
  registry.register(`${label}-csrf`, body.csrfToken);
  return { cookie: formatCookieHeader([...cookies]), csrf: body.csrfToken };
}

export async function readPrivateCover(baseUrl, coverPath, cookie) {
  const response = await fetch(`${baseUrl}${coverPath}/content`, {
    headers: { Cookie: cookie },
    redirect: "error",
    signal: AbortSignal.timeout(15_000),
  });
  if (
    response.status !== 200 ||
    response.headers.get("content-type") !== "image/jpeg" ||
    !response.headers.get("cache-control")?.includes("no-store") ||
    response.headers.get("x-content-type-options") !== "nosniff" ||
    response.body === null
  ) {
    await response.body?.cancel();
    throw new DeploymentContractError(
      `The authenticated recovery cover response is invalid (status ${response.status}).`,
    );
  }
  const reader = response.body.getReader();
  const chunks = [];
  let length = 0;
  try {
    while (true) {
      const { done, value } = await reader.read();
      if (done) break;
      length += value.byteLength;
      if (length > 1_048_576) {
        await reader.cancel();
        throw new DeploymentContractError(
          "The recovery cover exceeded its byte budget.",
        );
      }
      chunks.push(value);
    }
  } finally {
    reader.releaseLock();
  }
  if (length < 2)
    throw new DeploymentContractError("The recovery cover is empty.");
  const bytes = Buffer.concat(chunks, length);
  if (bytes[0] !== 0xff || bytes[1] !== 0xd8)
    throw new DeploymentContractError("The recovery cover is not JPEG.");
  return bytes;
}

export async function createCoverScenario(baseUrl, credential, registry) {
  const password = registry.mint("cover-account-password");
  registry.register("cover-setup-credential", credential);
  const setup = await request(baseUrl, "/api/v1/setup/complete", {
    method: "POST",
    json: { credential, username, password },
  });
  const auth = authMaterial(setup, registry, "source");
  const headers = {
    Cookie: auth.cookie,
    "X-CSRF-Token": auth.csrf,
    "Idempotency-Key": randomUUID(),
  };
  const library = decodeJsonBody(
    (
      await request(baseUrl, "/api/v1/libraries", {
        method: "POST",
        status: 201,
        headers,
        json: { name: "Recovery API covers" },
      })
    ).text,
  );
  const book = decodeJsonBody(
    (
      await request(baseUrl, `/api/v1/libraries/${library.id}/books`, {
        method: "POST",
        status: 201,
        headers: { ...headers, "Idempotency-Key": randomUUID() },
        json: {
          title: "Recovery API book",
          authors: ["Recovery Author"],
          format: "Print",
          copyMedium: "Physical",
        },
      })
    ).text,
  );
  const coverPath = `/api/v1/libraries/${library.id}/catalog-entries/${book.catalogEntryId}/cover`;
  await request(baseUrl, `${coverPath}?expectedRevision=0`, {
    method: "PUT",
    body: png,
    headers: {
      ...headers,
      "Content-Type": "image/png",
      "Idempotency-Key": randomUUID(),
    },
  });
  const bytes = await readPrivateCover(baseUrl, coverPath, auth.cookie);
  await request(baseUrl, `${coverPath}/content`, { status: 401 });
  return { coverPath, bytes, password, ...auth };
}

export async function assertRestoredCover(baseUrl, scenario, registry) {
  const login = await request(baseUrl, "/api/v1/auth/login", {
    method: "POST",
    json: { username, password: scenario.password },
  });
  const auth = authMaterial(login, registry, "restored");
  const bytes = await readPrivateCover(
    baseUrl,
    scenario.coverPath,
    auth.cookie,
  );
  if (!bytes.equals(scenario.bytes))
    throw new DeploymentContractError(
      "Restored authenticated cover bytes differ from the source.",
    );
  await request(baseUrl, `${scenario.coverPath}/content`, { status: 401 });
}

export async function assertCoverWriteBlocked(baseUrl, scenario) {
  await request(baseUrl, `${scenario.coverPath}?expectedRevision=1`, {
    method: "PUT",
    status: 503,
    body: png,
    headers: {
      Cookie: scenario.cookie,
      "X-CSRF-Token": scenario.csrf,
      "Content-Type": "image/png",
      "Idempotency-Key": randomUUID(),
    },
  });
}
