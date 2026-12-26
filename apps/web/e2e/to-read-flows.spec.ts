import { expect, test } from "./fixtures";
import { openBookActions } from "./ui";

const libraryId = "0198ba45-4b40-7d87-b299-5099e34e0a05";
const uuid = (tail: number) =>
  `0198ba45-4b40-7d87-b299-${String(tail).padStart(12, "0")}`;

test("put a book on the list from the library and drag it to the top", async ({
  page,
  books,
}) => {
  books.itemsByLibrary[libraryId] = [
    {
      id: uuid(201),
      catalogEntryId: uuid(301),
      workId: uuid(101),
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
      createdAt: "2026-08-17T12:00:00Z",
    },
  ];
  const entry = (number: number, title: string) => ({
    id: uuid(number),
    workId: null as string | null,
    title,
    author: null,
    note: null,
    addedAt: "2026-12-26T09:00:00Z",
    revision: 1,
    reading: null,
    book: null as object | null,
    match: null,
  });
  const items = [entry(11, "Kürk Mantolu Madonna"), entry(12, "İnce Memed")];
  let revision = 3;
  let move: unknown;

  await page.route("**/api/v1/to-read", (route) =>
    route.fulfill({ json: { revision, items } }),
  );
  await page.route("**/api/v1/to-read/works", (route) =>
    route.fulfill({
      json: {
        works: items.flatMap((item) =>
          item.workId === null
            ? []
            : [{ workId: item.workId, entryId: item.id, entryRevision: 1 }],
        ),
        recentlyFinished: [],
      },
    }),
  );
  await page.route("**/api/v1/to-read/entries**", (route) => {
    const added = {
      ...entry(13, "The Republic"),
      workId: uuid(101),
      book: {
        libraryId,
        copyId: uuid(201),
        catalogEntryId: uuid(301),
        coverDesign: null,
        hasCover: false,
        coverRevision: 0,
      },
    };
    items.push(added);
    revision += 1;
    return route.fulfill({
      status: 201,
      json: { listRevision: revision, entry: added },
    });
  });
  await page.route("**/api/v1/to-read/entries/*/position", (route) => {
    move = route.request().postDataJSON();
    const [moved] = items.splice(2, 1);
    items.unshift(moved);
    revision += 1;
    return route.fulfill({ json: { listRevision: revision, entry: moved } });
  });

  await page.goto(`/libraries/${libraryId}/books`);
  let card = await openBookActions(page, "The Republic");
  await card.getByRole("menuitem", { name: "Add to my list" }).click();
  await expect(page.getByText("The Republic is on your list.")).toBeVisible();
  card = await openBookActions(page, "The Republic");
  await expect(
    card.getByRole("menuitem", { name: "Take off my list" }),
  ).toBeVisible();
  await page.keyboard.press("Escape");
  await page.getByRole("link", { name: "Open the list" }).click();

  const list = page.getByRole("list", { name: "To read" });
  const titles = list.getByRole("heading", { level: 3 });
  await expect(titles).toHaveText([
    "Kürk Mantolu Madonna",
    "İnce Memed",
    "The Republic",
  ]);
  const handles = list.locator(".to-read__handle");
  const from = await handles.nth(2).boundingBox();
  const to = await handles.nth(0).boundingBox();
  if (from === null || to === null) throw new Error("The rows are not shown.");
  const x = from.x + from.width / 2;
  await page.mouse.move(x, from.y + from.height / 2);
  await page.mouse.down();
  await page.mouse.move(x, to.y + to.height / 2, { steps: 8 });
  await page.mouse.move(x, to.y + 2, { steps: 2 });
  await page.mouse.up();

  await expect(titles).toHaveText([
    "The Republic",
    "Kürk Mantolu Madonna",
    "İnce Memed",
  ]);
  await expect
    .poll(() => move)
    .toEqual({ expectedListRevision: 4, afterEntryId: null });
  await page.reload();
  await expect(titles.first()).toHaveText("The Republic");

  const hasHorizontalOverflow = await page.evaluate(
    () =>
      document.documentElement.scrollWidth >
      document.documentElement.clientWidth,
  );
  expect(hasHorizontalOverflow).toBe(false);
});
