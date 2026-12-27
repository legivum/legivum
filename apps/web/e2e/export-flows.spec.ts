import { readFile } from "node:fs/promises";

import { expect, test } from "./fixtures";

const libraryId = "0198ba45-4b40-7d87-b299-5099e34e0a05";

test("downloads the to-read list as a table", async ({ libraries, page }) => {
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
  await page.route("**/api/v1/to-read", (route) =>
    route.fulfill({
      json: {
        revision: 1,
        items: [
          {
            id: "0198ba45-4b40-7d87-b299-000000000011",
            workId: null,
            title: "Kürk Mantolu Madonna",
            author: "Sabahattin Ali",
            note: "a gift, maybe",
            addedAt: "2026-12-26T09:00:00Z",
            revision: 1,
            reading: null,
            book: null,
            match: null,
          },
        ],
      },
    }),
  );
  await page.goto("/");
  await page.getByRole("button", { name: "Account" }).click();
  await page.getByRole("menuitem", { name: "Download your data" }).click();
  await expect(page.getByRole("heading", { name: "Istanbul" })).toBeVisible();

  const downloading = page.waitForEvent("download");
  await page.getByRole("button", { name: "Download To read" }).click();
  const download = await downloading;
  expect(download.suggestedFilename()).toMatch(
    /^legivum-to-read-\d{4}-\d\d-\d\d\.csv$/u,
  );
  const text = await readFile(await download.path(), "utf8");
  expect(text.split("\r\n").slice(0, 2)).toEqual([
    "\uFEFFPosition,Title,Authors,Note,Added on",
    '1,Kürk Mantolu Madonna,Sabahattin Ali,"a gift, maybe",2026-12-26',
  ]);
  await expect(page.getByText("The file was saved.")).toBeVisible();

  const hasHorizontalOverflow = await page.evaluate(
    () =>
      document.documentElement.scrollWidth >
      document.documentElement.clientWidth,
  );
  expect(hasHorizontalOverflow).toBe(false);
});
