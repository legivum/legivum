import assert from "node:assert/strict";
import test from "node:test";

import { DeploymentContractError } from "../deployment/contract.mjs";
import {
  decodeJsonBody,
  formatCookieHeader,
  parseSetCookies,
  parseSetupLink,
  selectCookie,
  sendHttp,
} from "../deployment/lifecycle.mjs";

const ORIGIN = "http://127.0.0.1:5001";
const TOKEN = "A".repeat(43);
const CREDENTIAL = `v1.${TOKEN}`;
const VALID_LINK = `${ORIGIN}/setup#token=${CREDENTIAL}`;

test("parseSetupLink extracts the credential and fragment from a valid link", () => {
  const parsed = parseSetupLink(`${VALID_LINK}\n`, { origin: ORIGIN });
  assert.equal(parsed.setupUrl, `${ORIGIN}/setup`);
  assert.equal(parsed.credential, CREDENTIAL);
  assert.equal(parsed.fragment, `token=${CREDENTIAL}`);
});

test("parseSetupLink rejects a mismatched origin, path, query, and fragment", () => {
  assert.throws(
    () =>
      parseSetupLink(`http://127.0.0.1:9999/setup#token=${CREDENTIAL}`, {
        origin: ORIGIN,
      }),
    DeploymentContractError,
  );
  assert.throws(
    () =>
      parseSetupLink(`${ORIGIN}/other#token=${CREDENTIAL}`, { origin: ORIGIN }),
    DeploymentContractError,
  );
  assert.throws(
    () =>
      parseSetupLink(`${ORIGIN}/setup?x=1#token=${CREDENTIAL}`, {
        origin: ORIGIN,
      }),
    DeploymentContractError,
  );
  assert.throws(
    () =>
      parseSetupLink(`${ORIGIN}/setup#other=${CREDENTIAL}`, { origin: ORIGIN }),
    DeploymentContractError,
  );
});

test("parseSetupLink rejects a malformed token, extra lines, and oversize output", () => {
  assert.throws(
    () => parseSetupLink(`${ORIGIN}/setup#token=v1.short`, { origin: ORIGIN }),
    DeploymentContractError,
  );
  assert.throws(
    () =>
      parseSetupLink(`${ORIGIN}/setup#token=v1.${"A".repeat(43)}!`, {
        origin: ORIGIN,
      }),
    DeploymentContractError,
  );
  assert.throws(
    () => parseSetupLink(`${VALID_LINK}\n${VALID_LINK}`, { origin: ORIGIN }),
    DeploymentContractError,
  );
  assert.throws(
    () => parseSetupLink("x".repeat(9000), { origin: ORIGIN }),
    DeploymentContractError,
  );
  assert.throws(
    () => parseSetupLink(` ${VALID_LINK} `, { origin: ORIGIN }),
    DeploymentContractError,
  );
  assert.throws(
    () => parseSetupLink("ü".repeat(5000), { origin: ORIGIN }),
    DeploymentContractError,
  );
  assert.throws(() => parseSetupLink(VALID_LINK, {}), DeploymentContractError);
  assert.throws(
    () => parseSetupLink(null, { origin: ORIGIN }),
    DeploymentContractError,
  );
});

test("parseSetupLink never echoes the raw link in its error message", () => {
  assert.throws(
    () => parseSetupLink(`${ORIGIN}/setup#token=v1.short`, { origin: ORIGIN }),
    (error) => {
      assert.ok(!error.message.includes("v1.short"));
      return true;
    },
  );
});

test("parseSetCookies maps unique names and rejects ambiguous duplicates", () => {
  const cookies = parseSetCookies([
    "legivum_session=abc; Path=/; HttpOnly; SameSite=Strict",
    "legivum_antiforgery=csrfcookie; Path=/; HttpOnly",
  ]);
  assert.equal(cookies.get("legivum_session"), "abc");
  assert.equal(cookies.get("legivum_antiforgery"), "csrfcookie");
  assert.equal(cookies.size, 2);
  assert.throws(
    () =>
      parseSetCookies([
        "legivum_session=abc; Path=/",
        "legivum_session=final; Path=/",
      ]),
    DeploymentContractError,
  );
});

test("parseSetCookies rejects malformed, oversize, multiline, and padded entries", () => {
  assert.throws(
    () => parseSetCookies(["not-a-cookie"]),
    DeploymentContractError,
  );
  assert.throws(
    () => parseSetCookies(["=novalue; Path=/"]),
    DeploymentContractError,
  );
  assert.throws(
    () => parseSetCookies(["legivum_session= padded ; Path=/"]),
    DeploymentContractError,
  );
  assert.throws(
    () => parseSetCookies([`x=${"y".repeat(9000)}`]),
    DeploymentContractError,
  );
  assert.throws(
    () => parseSetCookies(["legivum_session=ok\r\nSet-Cookie: evil=1"]),
    DeploymentContractError,
  );
  assert.throws(
    () => parseSetCookies("legivum_session=ok"),
    DeploymentContractError,
  );
  assert.throws(() => parseSetCookies([42]), DeploymentContractError);
});

test("selectCookie returns a present value and fails closed without leaking it", () => {
  const cookies = parseSetCookies(["legivum_session=secretvalue; Path=/"]);
  assert.equal(selectCookie(cookies, "legivum_session"), "secretvalue");
  assert.throws(
    () => selectCookie(cookies, "legivum_missing"),
    (error) => {
      assert.ok(error instanceof DeploymentContractError);
      assert.ok(error.message.includes("legivum_missing"));
      assert.ok(!error.message.includes("secretvalue"));
      return true;
    },
  );
  assert.throws(
    () => selectCookie(cookies, "bad name"),
    DeploymentContractError,
  );
  assert.throws(
    () => selectCookie({}, "legivum_session"),
    DeploymentContractError,
  );
});

test("formatCookieHeader joins pairs and rejects a malformed pair", () => {
  const cookies = new Map([
    ["legivum_session", "abc"],
    ["legivum_antiforgery", "def"],
  ]);
  assert.equal(
    formatCookieHeader(cookies),
    "legivum_session=abc; legivum_antiforgery=def",
  );
  assert.throws(
    () => formatCookieHeader([["legivum_session", "has space"]]),
    DeploymentContractError,
  );
  assert.throws(
    () => formatCookieHeader([["legivum_session", "has;semicolon"]]),
    DeploymentContractError,
  );
  assert.throws(() => formatCookieHeader([]), DeploymentContractError);
});

test("decodeJsonBody parses valid JSON and fails closed on garbage", () => {
  assert.deepEqual(decodeJsonBody('{"username":"admin"}'), {
    username: "admin",
  });
  assert.throws(() => decodeJsonBody("<html>"), DeploymentContractError);
  assert.throws(() => decodeJsonBody(null), DeploymentContractError);
});

function respondWith(bodyText, { status = 200, headers = [] } = {}) {
  const responseHeaders = new Headers();
  for (const [name, value] of headers) {
    responseHeaders.append(name, value);
  }
  return async () =>
    new Response(bodyText, { status, headers: responseHeaders });
}

test("sendHttp returns status, content type, cookies, and body within budget", async () => {
  const result = await sendHttp({
    url: "http://example.test/api",
    timeoutMs: 1000,
    fetchImpl: respondWith('{"ok":true}', {
      status: 200,
      headers: [
        ["content-type", "application/json"],
        ["set-cookie", "legivum_session=abc; Path=/"],
        ["set-cookie", "legivum_antiforgery=def; Path=/"],
      ],
    }),
    createSignal: () => undefined,
  });
  assert.equal(result.status, 200);
  assert.equal(result.contentType, "application/json");
  assert.deepEqual(decodeJsonBody(result.text), { ok: true });
  const cookies = parseSetCookies(result.setCookies);
  assert.equal(cookies.get("legivum_session"), "abc");
  assert.equal(cookies.get("legivum_antiforgery"), "def");
});

test("sendHttp enforces the declared and actual body budgets and a positive timeout", async () => {
  await assert.rejects(
    sendHttp({
      url: "http://example.test/api",
      timeoutMs: 1000,
      maxBytes: 8,
      fetchImpl: respondWith("small", {
        headers: [["content-length", "1000000"]],
      }),
      createSignal: () => undefined,
    }),
    DeploymentContractError,
  );
  await assert.rejects(
    sendHttp({
      url: "http://example.test/api",
      timeoutMs: 1000,
      maxBytes: 8,
      fetchImpl: respondWith("small", {
        headers: [["content-length", "5junk"]],
      }),
      createSignal: () => undefined,
    }),
    DeploymentContractError,
  );
  await assert.rejects(
    sendHttp({
      url: "http://example.test/api",
      timeoutMs: 1000,
      maxBytes: 4,
      fetchImpl: async () => ({
        status: 200,
        headers: new Headers(),
        body: new ReadableStream({
          start(controller) {
            controller.enqueue(new TextEncoder().encode("12345"));
            controller.close();
          },
        }),
        text: async () => {
          throw new Error("unbounded text reader was used");
        },
      }),
      createSignal: () => undefined,
    }),
    DeploymentContractError,
  );
  await assert.rejects(
    sendHttp({
      url: "http://example.test/api",
      timeoutMs: 1000,
      maxBytes: 4,
      fetchImpl: respondWith("this body is longer than four bytes"),
      createSignal: () => undefined,
    }),
    DeploymentContractError,
  );
  await assert.rejects(
    sendHttp({
      url: "http://example.test/api",
      timeoutMs: 0,
      fetchImpl: respondWith("x"),
      createSignal: () => undefined,
    }),
    DeploymentContractError,
  );
});
