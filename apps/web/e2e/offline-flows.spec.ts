import { expect, test, waitForLibrarySync } from "./fixtures";
import { createCoverPng } from "./coverFixture";
import { breadcrumb } from "./ui";

const libraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de7";

test.use({ serviceWorkers: "allow" });

test("keeps visited libraries and books readable when the connection drops", async ({
  books,
  browserName,
  catalog,
  context,
  libraries,
  page,
}) => {
  test.skip(
    browserName !== "chromium",
    "The production service-worker journey is covered in Chromium; the full suite still runs in Firefox and WebKit with service workers isolated from page-scoped API fixtures.",
  );
  libraries.items = [
    {
      id: libraryId,
      name: "Istanbul",
      description: "Books at home",
      role: "Owner",
      createdAt: "2026-08-11T15:30:00Z",
      joinedAt: "2026-08-11T15:30:00Z",
    },
  ];
  books.itemsByLibrary[libraryId] = [
    {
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
      state: "Active",
      revision: 1,
      createdAt: "2026-08-13T13:30:00Z",
    },
  ];
  catalog.covers[`${libraryId}/01989d56-e1db-7d8f-8f38-4f4b5ec04df2`] = {
    revision: 1,
    bytes: await createCoverPng(page),
  };

  await page.goto("/libraries");
  await expect(page.getByRole("heading", { name: "Istanbul" })).toBeVisible();
  await page.getByRole("link", { name: "Istanbul", exact: true }).click();
  await expect(
    page.getByRole("article", { name: "A History of Philosophy" }),
  ).toBeVisible();
  await expect(page.locator("[data-book-cover] img")).toBeVisible();
  await expect(page.locator("[data-book-cover] img")).toHaveAttribute(
    "src",
    /^blob:/u,
  );
  await page.evaluate(async () => navigator.serviceWorker.ready);
  const cachePaths = await page.evaluate(async () => {
    const requests = await Promise.all(
      (await caches.keys()).map(async (name) =>
        (await caches.open(name)).keys(),
      ),
    );
    return requests.flat().map((request) => new URL(request.url).pathname);
  });
  expect(
    cachePaths.some((path) =>
      ["/api", "/auth", "/setup", "/health", "/openapi"].some(
        (prefix) => path === prefix || path.startsWith(`${prefix}/`),
      ),
    ),
  ).toBe(false);

  await waitForLibrarySync(page);
  libraries.available = false;
  books.available = false;
  await context.setOffline(true);
  await breadcrumb(page, "Libraries").click();
  await expect(page.getByText("Offline saved copy")).toBeVisible();
  await expect(page.getByRole("heading", { name: "Istanbul" })).toBeVisible();
  await expect(
    page.getByRole("heading", { name: "Create a library" }),
  ).toHaveCount(0);

  await page.getByRole("link", { name: "Istanbul", exact: true }).click();
  await expect(page.getByText("Offline saved copy")).toBeVisible();
  await expect(
    page.getByRole("article", { name: "A History of Philosophy" }),
  ).toBeVisible();
  await expect(page.getByRole("button", { name: "Add book" })).toHaveCount(0);
  await expect(page.getByRole("button", { name: /^Actions for / })).toHaveCount(
    0,
  );
  // The photo is on the device, so it is there after a new start as well.
  await expect(page.locator("[data-book-cover] img")).toBeVisible();
  await page.reload();
  await expect(page.getByText("Offline saved copy")).toBeVisible();
  await expect(page.locator("[data-book-cover] img")).toHaveAttribute(
    "src",
    /^blob:/u,
  );
  await page.screenshot({
    path: test.info().outputPath("offline-private-cover.png"),
    fullPage: true,
  });

  // Pages whose code is read only when they are opened: neither was opened
  // while there was a connection, so the code can only come from the cache.
  for (const [path, title] of [
    ["publishers", "Publisher names"],
    ["invitations", "Members & invites"],
  ] as const) {
    await page.goto(`/libraries/${libraryId}/${path}`);
    await expect(
      page.getByRole("heading", { level: 1, name: title }),
    ).toBeVisible();
  }
});
