import type { Page } from "@playwright/test";

import { expect, test } from "./fixtures";
import { chooseLanguage } from "./ui";

const libraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de7";
const invitationId = "01989d56-e1db-7d8f-8f38-4f4b5ec04df9";
const credential = `v1.${"A".repeat(43)}`;
const expiresAt = "2026-08-31T12:00:00Z";

const invitation = {
  id: invitationId,
  role: "Editor",
  allowsAccountCreation: true,
  effectiveAllowsAccountCreation: true,
  expiresAt,
  revision: 1,
  createdAt: "2026-08-24T12:00:00Z",
} as const;

test("an owner creates and revokes a one-time invitation", async ({ page }) => {
  let pending = false;
  let createCsrf: string | undefined;
  let revokeCsrf: string | undefined;

  await page.route(
    `**/api/v1/libraries/${libraryId}/invitations**`,
    async (route) => {
      const request = route.request();
      const path = new URL(request.url()).pathname;
      if (request.method() === "GET") {
        await route.fulfill({
          status: 200,
          contentType: "application/json",
          body: JSON.stringify({
            items: pending ? [invitation] : [],
            nextCursor: null,
          }),
        });
        return;
      }
      if (request.method() === "POST" && path.endsWith("/revoke")) {
        revokeCsrf = request.headers()["x-csrf-token"];
        expect(request.postDataJSON()).toEqual({ expectedRevision: 1 });
        pending = false;
        await route.fulfill({ status: 204 });
        return;
      }
      if (request.method() === "POST") {
        createCsrf = request.headers()["x-csrf-token"];
        expect(request.headers()["idempotency-key"]).toMatch(
          /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i,
        );
        expect(request.postDataJSON()).toEqual({ role: "Editor" });
        pending = true;
        await route.fulfill({
          status: 201,
          contentType: "application/json",
          body: JSON.stringify({ ...invitation, credential }),
        });
        return;
      }
      await route.abort();
    },
  );

  await page.goto(`/libraries/${libraryId}/invitations`);
  await expect(
    page.getByRole("heading", { name: "Members & invites", exact: true }),
  ).toBeVisible();
  await expect(
    page.getByText("There are no pending invitations."),
  ).toBeVisible();

  await page.getByRole("button", { name: "Create invitation" }).click();
  await expect(page.getByLabel("Invitation link")).toHaveValue(
    `${new URL(page.url()).origin}/join#${credential}`,
  );
  await expect(page.getByText("Can create an account")).toBeVisible();
  expect(createCsrf).toBe("csrf-token-value");

  await page.getByRole("button", { name: "Revoke" }).click();
  await expect(page.getByText("Invitation revoked.")).toBeVisible();
  await expect(page.getByText("Can create an account")).toHaveCount(0);
  expect(revokeCsrf).toBe("csrf-token-value");

  await chooseLanguage(page, "Türkçe");
  await expect(
    page.getByRole("heading", { name: "Üyeler ve davetler", exact: true }),
  ).toBeVisible();
  await expect(page.locator("html")).toHaveAttribute("lang", "tr");
  expect(await hasHorizontalOverflow(page)).toBe(false);
});

test("an owner changes a member role and removes access", async ({ page }) => {
  const memberId = "01989d56-e1db-7d8f-8f38-4f4b5ec04da1";
  let members = [
    {
      accountId: memberId,
      username: "AdaReader",
      role: "Editor",
      joinedAt: "2026-08-25T12:00:00Z",
    },
    {
      accountId: "00000000-0000-0000-0000-0000000000a1",
      username: "FirstAdmin",
      role: "Owner",
      joinedAt: "2026-08-24T12:00:00Z",
    },
  ];
  let roleCsrf: string | undefined;
  let removeCsrf: string | undefined;

  await page.route(`**/api/v1/libraries/${libraryId}/invitations**`, (route) =>
    route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify({ items: [], nextCursor: null }),
    }),
  );
  await page.route(
    `**/api/v1/libraries/${libraryId}/members**`,
    async (route) => {
      const request = route.request();
      if (request.method() === "GET") {
        await route.fulfill({
          status: 200,
          contentType: "application/json",
          body: JSON.stringify({ items: members, nextCursor: null }),
        });
        return;
      }
      if (request.method() === "PATCH") {
        roleCsrf = request.headers()["x-csrf-token"];
        expect(request.postDataJSON()).toEqual({ role: "Admin" });
        members = members.map((member) =>
          member.accountId === memberId ? { ...member, role: "Admin" } : member,
        );
        await route.fulfill({ status: 204 });
        return;
      }
      if (request.method() === "DELETE") {
        removeCsrf = request.headers()["x-csrf-token"];
        members = members.filter((member) => member.accountId !== memberId);
        await route.fulfill({ status: 204 });
        return;
      }
      await route.abort();
    },
  );

  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto(`/libraries/${libraryId}/invitations`);
  const role = page.getByRole("combobox", { name: "Role for AdaReader" });
  await expect(role).toHaveValue("Editor");
  await expect(page.getByRole("main").getByText("FirstAdmin")).toBeVisible();
  await expect(page.getByText("Owner", { exact: true })).toBeVisible();

  await role.selectOption("Admin");
  await expect(page.getByText("AdaReader's role was updated.")).toBeVisible();
  await expect(role).toHaveValue("Admin");
  expect(roleCsrf).toBe("csrf-token-value");

  await page.getByRole("button", { name: "Remove" }).click();
  await expect(
    page.getByText(
      "Press Confirm removal to remove AdaReader from this library.",
    ),
  ).toBeVisible();
  expect(removeCsrf).toBeUndefined();
  await page.getByRole("button", { name: "Confirm removal" }).click();
  await expect(
    page.getByText("AdaReader was removed from this library."),
  ).toBeVisible();
  await expect(
    page.getByRole("combobox", { name: "Role for AdaReader" }),
  ).toHaveCount(0);
  expect(removeCsrf).toBe("csrf-token-value");
  expect(await hasHorizontalOverflow(page)).toBe(false);
});

test("a recipient joins from memory without disclosing the fragment", async ({
  page,
  identity,
}) => {
  identity.me = "unauthenticated";
  identity.setupRequired = false;
  let inspectedUrl: string | undefined;
  let acceptedBody: unknown;

  await page.route("**/api/v1/invitations/inspect", async (route) => {
    inspectedUrl = route.request().url();
    expect(route.request().postDataJSON()).toEqual({ credential });
    expect(new URL(page.url()).hash).toBe("");
    await route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify({
        libraryName: "Istanbul",
        role: "Editor",
        expiresAt,
        allowsAccountCreation: true,
      }),
    });
  });
  await page.route("**/api/v1/invitations/accept-new", async (route) => {
    acceptedBody = route.request().postDataJSON();
    await route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify({
        accountId: "01989d56-e1db-7d8f-8f38-4f4b5ec04dfa",
        username: "InvitedReader",
        isInstanceAdmin: false,
        libraryId,
        role: "Editor",
        csrfToken: "invited-csrf",
      }),
    });
  });

  await page.goto(`/join#${credential}`);
  await expect(page).toHaveURL("/join");
  await expect(page.getByRole("heading", { name: "Istanbul" })).toBeVisible();
  await expect(
    page.getByRole("heading", { name: "Create an account" }),
  ).toBeVisible();
  expect(inspectedUrl).not.toContain(credential);

  await chooseLanguage(page, "Türkçe", "Language EN");
  await expect(
    page.getByRole("heading", { name: "Hesap oluştur" }),
  ).toBeVisible();
  await expect(page.locator("html")).toHaveAttribute("lang", "tr");

  await page.locator("#join-repeat-password").focus();
  await expect(page.locator("#join-repeat-password")).toBeFocused();
  const password = "a sufficiently long password";
  await page.locator("#join-new-username").fill("InvitedReader");
  await page.locator("#join-new-password").fill(password);
  await page.locator("#join-repeat-password").fill(password);
  await page.getByRole("button", { name: "Hesap oluştur ve katıl" }).click();

  await expect(page).toHaveURL(`/libraries/${libraryId}/books`);
  expect(acceptedBody).toEqual({
    credential,
    username: "InvitedReader",
    password,
  });
  const browserState = await page.evaluate(() => ({
    local: JSON.stringify(window.localStorage),
    session: JSON.stringify(window.sessionStorage),
    url: window.location.href,
  }));
  expect(browserState.local).not.toContain(credential);
  expect(browserState.session).not.toContain(credential);
  expect(browserState.url).not.toContain(credential);
  expect(await hasHorizontalOverflow(page)).toBe(false);
});

test("a signed-in recipient accepts with the current account", async ({
  page,
}) => {
  let acceptCsrf: string | undefined;
  await page.route("**/api/v1/invitations/inspect", (route) =>
    route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify({
        libraryName: "Adana",
        role: "Viewer",
        expiresAt,
        allowsAccountCreation: false,
      }),
    }),
  );
  await page.route("**/api/v1/invitations/accept", async (route) => {
    acceptCsrf = route.request().headers()["x-csrf-token"];
    expect(route.request().postDataJSON()).toEqual({ credential });
    await route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify({ libraryId, role: "Viewer" }),
    });
  });

  await page.goto(`/join#${credential}`);
  await expect(page).toHaveURL("/join");
  await expect(
    page.getByText("You are signed in as FirstAdmin."),
  ).toBeVisible();
  await page.getByRole("button", { name: "Join with this account" }).click();

  await expect(page).toHaveURL(`/libraries/${libraryId}/books`);
  expect(acceptCsrf).toBe("csrf-token-value");
});

async function hasHorizontalOverflow(page: Page) {
  return page.evaluate(
    () =>
      document.documentElement.scrollWidth >
      document.documentElement.clientWidth,
  );
}
