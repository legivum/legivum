import { expect, test } from "./fixtures";
import { openBookActions } from "./ui";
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
  const card = await openBookActions(page, "The Republic");
  await card.getByRole("menuitem", { name: "Change cover" }).click();
  // Without a photo the editor opens on the generated designs.
  await expect(
    page.getByRole("button", { name: "Use this design" }),
  ).toBeVisible();
  await expect(page.getByRole("button", { name: "Close" })).toBeFocused();
  await page.keyboard.press("Tab");
  await expect(
    page.getByRole("button", { name: "Design", exact: true }),
  ).toBeFocused();
  await page.keyboard.press("Shift+Tab");
  await expect(page.getByRole("button", { name: "Close" })).toBeFocused();
  await page.keyboard.press("Escape");
  await expect(page.getByRole("dialog")).toHaveCount(0);
  // Focus returns to the book's actions button, which reopens the editor
  // from the keyboard.
  await expect(
    card.getByRole("button", { name: /^Actions for / }),
  ).toBeFocused();
  await page.keyboard.press("Enter");
  await expect(
    card.getByRole("menuitem", { name: "Start reading" }),
  ).toBeFocused();
  await card.getByRole("menuitem", { name: "Change cover" }).focus();
  await page.keyboard.press("Enter");
  await expect(page.getByRole("dialog")).toBeVisible();

  // A generated design, chosen without a photo, shows on the card.
  await page.getByRole("button", { name: "Band" }).click();
  await page.getByRole("button", { name: "Teal" }).click();
  await page.getByRole("button", { name: "Use this design" }).click();
  await expect(page.getByText("Design saved.")).toBeVisible();
  expect(catalog.covers[`${libraryId}/${catalogEntryId}`]).toMatchObject({
    revision: 1,
    design: "band:7",
  });
  await expect(
    card.locator("[data-book-cover].cover--band.cloth-7"),
  ).toBeVisible();

  // A photo is straightened on the device and uploaded as a JPEG.
  await page.getByRole("button", { name: "Photo", exact: true }).click();
  const pixels = await createCoverPng(page);
  await page.getByLabel("Choose a photo").setInputFiles({
    name: "private-cover.png",
    mimeType: "image/png",
    buffer: pixels,
  });
  await expect(
    page.getByRole("button", { name: "Top left corner" }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Save cover" }).click();
  await expect(page.getByText("Cover saved.")).toBeVisible();
  await expect(card.locator("[data-book-cover] img")).toBeVisible();
  const saved = catalog.covers[`${libraryId}/${catalogEntryId}`];
  expect(saved.revision).toBe(2);
  expect([...(saved.bytes ?? Buffer.alloc(0)).subarray(0, 2)]).toEqual([
    0xff, 0xd8,
  ]);

  await page.getByRole("button", { name: "Remove cover" }).click();
  await expect(page.getByText("Cover removed.")).toBeVisible();
  await expect(card.locator("[data-book-cover] img")).toHaveCount(0);
  expect(catalog.covers[`${libraryId}/${catalogEntryId}`]).toMatchObject({
    revision: 3,
    bytes: null,
    design: "band:7",
  });
});
