import { cleanup, render, screen, within } from "@testing-library/react";
import { HttpResponse, http } from "msw";
import { I18nextProvider } from "react-i18next";
import { createMemoryRouter, RouterProvider } from "react-router";
import { afterEach, beforeEach, expect, it } from "vitest";
import { userEvent } from "vitest/browser";

import { appRoutes } from "../../app/router";
import { createAppI18n } from "../../shared/i18n/i18n";
import { apiWorker } from "../../test/mocks/apiWorker";
import { authenticatedMe } from "../../test/mocks/identityHandlers";
import type { PastImport, UndoPreview } from "./undoApi";

const libraryId = "0198ba45-4b40-7d87-b299-5099e34e0001";
const importId = "0198ba45-4b40-7d87-b299-5099e34e0003";
const imports = `/api/v1/libraries/${libraryId}/book-imports`;
const token = "a".repeat(64);

const past: PastImport = {
  id: importId,
  source: "goodreads",
  createdAt: "2026-12-28T20:07:00Z",
  bookCount: 9,
  undoneAt: null,
  keptCount: null,
};
const preview: UndoPreview = {
  import: past,
  removes: {
    books: 6,
    readings: 5,
    ratings: 3,
    notes: 2,
    toRead: 2,
    categories: 1,
    returnsToList: 1,
  },
  keptCount: 1,
  kept: [{ title: "Tutunamayanlar", reason: "Cover" }],
  confirmationToken: token,
};
const nothing = {
  books: 0,
  readings: 0,
  ratings: 0,
  notes: 0,
  toRead: 0,
  categories: 0,
  returnsToList: 0,
};

let listed: PastImport[];
let confirmed: unknown[];

beforeEach(() => {
  listed = [past];
  confirmed = [];
  apiWorker.use(
    authenticatedMe(),
    http.get(`/api/v1/libraries/${libraryId}`, () =>
      HttpResponse.json({
        id: libraryId,
        name: "Ev",
        description: null,
        role: "Owner",
        createdAt: "2026-12-20T12:00:00Z",
        joinedAt: "2026-12-20T12:00:00Z",
      }),
    ),
    http.get(imports, () => HttpResponse.json({ items: listed })),
    http.get(`${imports}/:importId/undo`, () => HttpResponse.json(preview)),
    http.post(`${imports}/:importId/undo`, async ({ request, params }) => {
      confirmed.push({
        ...((await request.json()) as object),
        importId: params.importId,
      });
      const undone = {
        ...past,
        undoneAt: "2027-01-01T09:00:00Z",
        keptCount: 1,
      };
      listed = [undone];
      return HttpResponse.json(undone);
    }),
  );
});
afterEach(cleanup);

async function open() {
  render(
    <I18nextProvider
      i18n={await createAppI18n({ storage: { getItem: () => "tr" } })}
    >
      <RouterProvider
        router={createMemoryRouter(appRoutes, {
          initialEntries: [`/libraries/${libraryId}/import`],
        })}
      />
    </I18nextProvider>,
  );
}
const openDialog = async () => {
  await userEvent.click(
    await screen.findByRole("button", { name: /28 Aralık 2026.*geri al/u }),
  );
  return within(screen.getByRole("dialog"));
};
const press = (name: string) =>
  userEvent.click(screen.getByRole("button", { name }));

it("shows what goes and what stays before it deletes", async () => {
  await open();
  expect(await screen.findByText("Goodreads · 9 kitap")).toBeVisible();
  const dialog = await openDialog();
  const goes = (await dialog.findByText("Silinecek")).closest("section");
  expect(goes).toHaveTextContent("6 kitap, 5 okuma, 3 puan ve 2 not");
  expect(goes).toHaveTextContent("2 kitap Okuyacaklarım listenden");
  expect(goes).toHaveTextContent("1 kategori, içinde başka kitap yok");
  expect(goes).toHaveTextContent("1 kitap Okuyacaklarım listene geri döner.");
  const stays = dialog.getByText("Kalacak: 1 kitap").closest("section");
  expect(stays).toHaveTextContent(/Tutunamayanlar.*Kapağı veya sırtı değişti/u);
  expect(dialog.getByText(/Silinenler geri gelmez/u)).toBeVisible();

  // Backing out changes nothing.
  await press("Vazgeç");
  expect(screen.queryByRole("dialog")).toBeNull();
  expect(confirmed).toEqual([]);

  await openDialog();
  await userEvent.click(
    await screen.findByRole("button", { name: "Kalıcı olarak sil" }),
  );
  expect(
    await screen.findByText("Aktarma geri alındı. 1 kitap kaldı."),
  ).toBeVisible();
  expect(confirmed).toEqual([{ confirmationToken: token, importId }]);
  expect(
    await screen.findByText(/9 kitap · 1 Oca 2027 günü geri alındı, 1 kitap/u),
  ).toBeVisible();
  expect(screen.queryByRole("button", { name: /geri al$/u })).toBeNull();
});

it("looks again when something changed after the preview", async () => {
  let looked = 0;
  apiWorker.use(
    http.get(`${imports}/:importId/undo`, () =>
      HttpResponse.json(
        ++looked === 1
          ? preview
          : {
              ...preview,
              removes: nothing,
              keptCount: 103,
              kept: Array.from({ length: 100 }, (_, index) => ({
                title: `Kitap ${String(index)}`,
                reason: "Details",
              })),
            },
      ),
    ),
    http.post(`${imports}/:importId/undo`, () =>
      HttpResponse.json({ code: "changed" }, { status: 409 }),
    ),
  );
  await open();
  const dialog = await openDialog();
  await userEvent.click(
    await dialog.findByRole("button", { name: "Kalıcı olarak sil" }),
  );
  expect(await dialog.findByRole("alert")).toHaveTextContent(
    "hiçbir şey silinmedi",
  );
  // Now everything is in use, so there is nothing to agree to.
  expect(
    await dialog.findByText("Bu aktarmadan silinecek bir şey kalmadı."),
  ).toBeVisible();
  expect(dialog.getByText("ve 3 kitap daha")).toBeInTheDocument();
  expect(
    dialog.queryByRole("button", { name: "Kalıcı olarak sil" }),
  ).toBeNull();
});

it("says when the server is away, and tries again", async () => {
  let away = true;
  apiWorker.use(
    http.get(imports, () => (away ? HttpResponse.error() : undefined)),
    http.get(`${imports}/:importId/undo`, () =>
      away ? HttpResponse.error() : undefined,
    ),
  );
  await open();
  expect(await screen.findByRole("alert")).toHaveTextContent(
    "Önceki aktarmaların yüklenemedi.",
  );
  // A file can still be chosen.
  expect(screen.getByLabelText("Dosyayı seç")).toBeEnabled();
  away = false;
  await press("Yeniden dene");
  await screen.findByText("Goodreads · 9 kitap");
  away = true;
  const dialog = await openDialog();
  expect(await dialog.findByRole("alert")).toHaveTextContent(
    "Sunucuya ulaşılamadı",
  );
  away = false;
  await userEvent.click(dialog.getByRole("button", { name: "Yeniden dene" }));
  expect(await dialog.findByText("Silinecek")).toBeVisible();
});

it("says nothing without imports, nor on a server that does not know them", async () => {
  listed = [];
  await open();
  await screen.findByLabelText("Dosyayı seç");
  expect(screen.queryByText("Önceki aktarmaların")).toBeNull();
  cleanup();

  let asked = false;
  apiWorker.use(
    http.get(imports, () => {
      asked = true;
      return new HttpResponse(null, { status: 405 });
    }),
  );
  await open();
  await expect.poll(() => asked).toBe(true);
  expect(screen.queryByText("Önceki aktarmaların")).toBeNull();
  expect(screen.queryByRole("alert")).toBeNull();
});
