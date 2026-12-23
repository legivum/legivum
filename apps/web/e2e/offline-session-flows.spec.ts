import type { Page } from "@playwright/test";

import { expect, test, waitForLibrarySync } from "./fixtures";
import { signOut } from "./ui";

const libraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de7";
const library = {
  id: libraryId,
  name: "Istanbul",
  description: "Books at home",
  role: "Owner",
  createdAt: "2026-08-11T15:30:00Z",
  joinedAt: "2026-08-11T15:30:00Z",
};
const book = {
  id: "01989d56-e1db-7d8f-8f38-4f4b5ec04df1",
  catalogEntryId: "01989d56-e1db-7d8f-8f38-4f4b5ec04df2",
  workId: "01989d56-e1db-7d8f-8f38-4f4b5ec04df3",
  title: "A History of Philosophy",
  subtitle: null,
  isbn: "9780192854188",
  format: "Print",
  medium: "Physical",
  scope: "Local",
  sharedEditionId: null,
  authors: ["Frederick Copleston"],
  translators: [],
  state: "Active" as const,
  revision: 1,
  createdAt: "2026-08-13T13:30:00Z",
};

const partitions = (page: Page) =>
  page.evaluate(async () =>
    (await indexedDB.databases())
      .map((database) => database.name ?? "")
      .filter((name) => name.startsWith("legivum-offline-")),
  );

async function fillLogin(page: Page) {
  await page.getByLabel("Username").fill("FirstAdmin");
  await page.getByLabel("Password", { exact: true }).fill("a long password");
  await page.getByRole("button", { name: "Sign in", exact: true }).click();
}

test.describe("without a connection", () => {
  test.use({ serviceWorkers: "allow" });

  test("launches, signs out, and closes the old session before the next one", async ({
    books,
    browserName,
    context,
    identity,
    libraries,
    page,
  }) => {
    test.skip(
      browserName !== "chromium",
      "The production service-worker journey is covered in Chromium; the full suite still runs in Firefox and WebKit with service workers isolated from page-scoped API fixtures.",
    );
    libraries.items = [library];
    books.itemsByLibrary[libraryId] = [book];
    await page.goto("/libraries");
    await page.getByRole("link", { name: "Istanbul", exact: true }).click();
    await expect(page.getByRole("article", { name: book.title })).toBeVisible();
    await waitForLibrarySync(page);
    await page.evaluate(async () => navigator.serviceWorker.ready);
    // The worker controls pages loaded after it was installed.
    await page.reload();
    await expect(page.getByRole("article", { name: book.title })).toBeVisible();

    identity.me = "unreachable";
    identity.logout = "unreachable";
    libraries.available = false;
    books.available = false;
    await context.setOffline(true);
    await page.goto(`/libraries/${libraryId}/books`);
    await expect(
      page.getByText(/this is the copy saved on this device/i),
    ).toBeVisible();
    await expect(page.getByRole("article", { name: book.title })).toBeVisible();

    await signOut(page);
    await expect(
      page.getByText(/signed out on this device/i).first(),
    ).toBeVisible();
    await page.goto("/");
    await expect(page).toHaveURL(/\/login$/u);
    await expect(
      page.getByText(/previous session isn.t closed on the server/i),
    ).toBeVisible();
    identity.requests.length = 0;
    await fillLogin(page);
    await expect(page.getByText(/so you can.t sign in/i)).toBeVisible();
    expect(identity.requests).not.toContain("login");
    expect(await partitions(page)).toHaveLength(1);

    // Back online: the cookie's session is closed with its own fresh token.
    identity.me = "authenticated";
    identity.logout = "success";
    identity.account.csrfToken = "fresh-csrf-token";
    identity.requests.length = 0;
    await context.setOffline(false);
    // Chromium's emulation forgets the offline state on navigation, so the
    // page would never hear that the connection is back.
    await page.evaluate(() => window.dispatchEvent(new Event("online")));
    await expect(page.getByText(/so you can.t sign in/i)).toBeHidden();
    // The message goes when closing starts, so wait for the requests themselves.
    await expect
      .poll(() => identity.requests.slice(0, 2))
      .toEqual(["me", "logout"]);
    expect(identity.logoutCsrf).toBe("fresh-csrf-token");

    // Someone else signs in and sees nothing of the first reader's copy.
    identity.account = {
      accountId: "00000000-0000-0000-0000-0000000000b2",
      username: "SecondReader",
      isInstanceAdmin: false,
      csrfToken: "second-csrf-token",
    };
    libraries.items = [];
    libraries.available = true;
    books.available = true;
    await fillLogin(page);
    await expect(
      page.getByRole("heading", { name: /hello, SecondReader/i }),
    ).toBeVisible();
    await page.goto("/libraries");
    await expect(page.getByRole("button", { name: "Account" })).toBeVisible();
    await expect(page.getByText("Istanbul")).toHaveCount(0);
  });
});

test("keeps deleted local data deleted across a reload", async ({
  libraries,
  page,
}) => {
  libraries.items = [library];
  await page.goto("/libraries");
  await expect(page.getByRole("heading", { name: "Istanbul" })).toBeVisible();
  await waitForLibrarySync(page);
  await page.getByRole("button", { name: "Account" }).click();
  await page
    .getByRole("menuitem", { name: "Delete my data on this device" })
    .click();
  const dialog = page.getByRole("dialog");
  await dialog.getByRole("button", { name: "Delete data" }).click();
  await expect(dialog).toBeHidden();
  const deleted = page.getByText(/works again after you sign in again/i);
  await expect(deleted).toBeVisible();
  expect(await partitions(page)).toEqual([]);

  let pulls = 0;
  page.on("request", (request) => {
    if (new URL(request.url()).pathname === "/api/v1/sync/libraries")
      pulls += 1;
  });
  await page.reload();
  await expect(deleted).toBeVisible();
  // The library list itself still comes from the server.
  await expect(page.getByRole("heading", { name: "Istanbul" })).toBeVisible();
  expect(pulls).toBe(0);
  expect(await partitions(page)).toEqual([]);
});
