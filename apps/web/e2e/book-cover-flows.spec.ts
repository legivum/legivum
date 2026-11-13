import { expect, test } from "./fixtures";
import { createCoverPng } from "./coverFixture";

const libraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de7";
const catalogEntryId = "01989d56-e1db-7d8f-9f38-000000000001";

test("an editor adds and removes a private cover through the authenticated book card", async ({
  page,
  libraries,
  books,
  catalog,
}) => {
  libraries.items = [
    {
      id: libraryId,
      name: "Istanbul",
      description: null,
      role: "Owner",
      createdAt: "2026-08-11T15:30:00Z",
      joinedAt: "2026-08-11T15:30:00Z",
    },
  ];
  books.itemsByLibrary[libraryId] = [
    {
      id: "01989d56-e1db-7d8f-af38-000000000001",
      catalogEntryId,
      workId: "01989d56-e1db-7d8f-bf38-000000000001",
      title: "The Republic",
      subtitle: null,
      isbn: null,
      format: "Print",
      medium: "Physical",
      scope: "Local",
      sharedEditionId: null,
      authors: ["Plato"],
      translators: [],
      state: "Active",
      revision: 1,
      createdAt: "2026-08-13T13:30:00Z",
    },
  ];

  await page.goto(`/libraries/${libraryId}/books`);
  await expect(
    page.getByRole("heading", { name: "The Republic" }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Manage cover" }).click();
  await expect(
    page.getByText("This book has no private cover yet."),
  ).toBeVisible();
  await expect(page.getByRole("button", { name: "Close" })).toBeFocused();
  await page.keyboard.press("Tab");
  await expect(page.getByLabel("Choose a JPEG or PNG")).toBeFocused();
  await page.keyboard.press("Tab");
  await expect(page.getByRole("button", { name: "Save cover" })).toBeFocused();
  await page.keyboard.press("Shift+Tab");
  await expect(page.getByLabel("Choose a JPEG or PNG")).toBeFocused();
  await page.keyboard.press("Shift+Tab");
  await expect(page.getByRole("button", { name: "Close" })).toBeFocused();
  await page.keyboard.press("Escape");
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await expect(
    page.getByRole("button", { name: "Manage cover" }),
  ).toBeFocused();
  await page.keyboard.press("Enter");
  await expect(page.getByRole("dialog")).toBeVisible();

  const pixels = await createCoverPng(page);
  expect(pixels.length).toBeGreaterThan(0);
  await page.getByLabel("Choose a JPEG or PNG").setInputFiles({
    name: "private-cover.png",
    mimeType: "image/png",
    buffer: pixels,
  });
  await page.getByRole("button", { name: "Save cover" }).click();
  await expect(page.getByText("Cover saved.")).toBeVisible();
  await expect(page.locator("[data-book-cover] img")).toBeVisible();
  expect(catalog.covers[`${libraryId}/${catalogEntryId}`]).toMatchObject({
    revision: 1,
    bytes: pixels,
  });

  await page.getByRole("button", { name: "Remove cover" }).click();
  await expect(page.getByText("Cover removed.")).toBeVisible();
  await expect(page.locator("[data-book-cover] img")).toHaveCount(0);
  expect(catalog.covers[`${libraryId}/${catalogEntryId}`]).toEqual({
    revision: 2,
    bytes: null,
  });
});
