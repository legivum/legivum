import { expect, test } from "./fixtures";
import { searchBooks } from "./ui";

const libraryId = "0198c014-6d62-7639-a69a-5b85d8741581";
const locationId = "0198c014-6d62-7639-a69a-5b85d8741582";
const copyId = "0198c014-6d62-7639-a69a-5b85d8741583";

test("search accessible shelves and keep filters in the URL", async ({
  page,
  libraries,
}) => {
  libraries.items = [
    {
      id: libraryId,
      name: "Adana",
      description: "Books at home",
      role: "Owner",
      createdAt: "2026-08-24T12:00:00Z",
      joinedAt: "2026-08-24T12:00:00Z",
    },
  ];
  const requestedQueries: URLSearchParams[] = [];
  await page.route("**/api/v1/search/books**", async (route) => {
    requestedQueries.push(new URL(route.request().url()).searchParams);
    await route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify({
        items: [
          {
            copyId,
            catalogEntryId: "0198c014-6d62-7639-a69a-5b85d8741584",
            editionId: "0198c014-6d62-7639-a69a-5b85d8741585",
            workId: "0198c014-6d62-7639-a69a-5b85d8741586",
            title: "The Republic",
            subtitle: null,
            isbn: "9780140455113",
            format: "Print",
            medium: "Physical",
            copyState: "Active",
            libraryId,
            libraryName: "Adana",
            locationId,
            locationName: "Top shelf",
            authors: ["Plato"],
            translators: ["Robin Waterfield"],
            readingId: "0198c014-6d62-7639-a69a-5b85d8741587",
            readingStatus: "Completed",
            hasCompleted: true,
            createdAt: "2026-08-24T12:00:00Z",
          },
        ],
        nextCursor: null,
      }),
    });
  });
  await page.route(
    `**/api/v1/libraries/${libraryId}/locations`,
    async (route) => {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify({
          items: [
            { id: locationId, name: "Top shelf", parentLocationId: null },
          ],
        }),
      });
    },
  );

  await page.goto("/");
  await searchBooks(page, "Republic");

  const result = page.getByRole("link", { name: /The Republic/ });
  await expect(result).toBeVisible();
  await expect(result).toHaveAttribute(
    "href",
    `/libraries/${libraryId}/copies/${copyId}`,
  );
  await expect(page.getByText("Adana, Top shelf")).toBeVisible();
  await expect(result.getByRole("img", { name: "Read" })).toBeVisible();
  await expect(page).toHaveURL(/\/search\?q=Republic/);

  await page.getByLabel("Library").selectOption(libraryId);
  await page.getByLabel("Location").selectOption(locationId);
  await page
    .getByRole("group", { name: "Reading status" })
    .getByRole("button", { name: "Not finished" })
    .click();
  await expect
    .poll(() => requestedQueries.at(-1)?.get("readingStatus"))
    .toBe("NotStarted,Reading,Paused,Abandoned");
  await expect(page).toHaveURL(/show=unfinished/);
  await expect(page).toHaveURL(new RegExp(`libraryId=${libraryId}`));
  await expect(page).toHaveURL(new RegExp(`locationId=${locationId}`));

  const hasHorizontalOverflow = await page.evaluate(
    () =>
      document.documentElement.scrollWidth >
      document.documentElement.clientWidth,
  );
  expect(hasHorizontalOverflow).toBe(false);
});
