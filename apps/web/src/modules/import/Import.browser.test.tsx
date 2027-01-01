import {
  cleanup,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { HttpResponse, http } from "msw";
import { I18nextProvider } from "react-i18next";
import { createMemoryRouter, RouterProvider } from "react-router";
import { afterEach, beforeEach, expect, it } from "vitest";
import { userEvent } from "vitest/browser";

import { appRoutes } from "../../app/router";
import { createAppI18n } from "../../shared/i18n/i18n";
import { apiWorker } from "../../test/mocks/apiWorker";
import { authenticatedMe } from "../../test/mocks/identityHandlers";
import type { ImportOutcome, ImportRow } from "./importRows";

const libraryId = "0198ba45-4b40-7d87-b299-5099e34e0001";
const entryId = "0198ba45-4b40-7d87-b299-5099e34e0002";
const root = `/api/v1/libraries/${libraryId}`;

const file = (rows: readonly string[]) =>
  new File(
    [
      [
        "Book Id,Title,Author,Additional Authors,ISBN13,My Rating,Date Read,Bookshelves,Exclusive Shelf,Owned Copies",
        ...rows,
      ].join("\n"),
    ],
    "goodreads_library_export.csv",
    { type: "text/csv" },
  );
const list = [
  '1,Kürk Mantolu Madonna,Sabahattin Ali,,"=""9789753638029""",3.25,2024/05/17,roman,read,0',
  "2,Tutunamayanlar,Oğuz Atay,,,0,,to-read,to-read,0",
  "3,İnce Memed,Yaşar Kemal,,,4,,roman,read,0",
  "4,,Adsız,,,0,,,read,0",
];

let compared: ImportRow[][];
let sent: ImportRow[][];
let importIds: unknown[];
let role: string;

const match = {
  libraryId,
  libraryName: "Ev",
  copyId: entryId,
  catalogEntryId: entryId,
  title: "İnce Memed",
  authors: ["Yaşar Kemal"],
  isbn: null,
  wasImported: false,
};

function answer(row: ImportRow): ImportOutcome {
  const base = { sourceId: row.sourceId, match: null, problem: null };
  if (row.sourceId === "3" && !row.isAnotherBook)
    return row.sameAsCatalogEntryId === entryId
      ? { ...base, status: "Existing", adds: ["Reading", "Rating"], match }
      : { ...base, status: "Doubtful", adds: [], match };
  return {
    ...base,
    status: "New",
    adds: row.place === "None" ? ["ToRead"] : ["Book", "Reading"],
  };
}

const handler = (path: string, seen: () => ImportRow[][]) =>
  http.post(`${root}/book-imports${path}`, async ({ request }) => {
    const { rows, importId } = (await request.json()) as {
      rows: ImportRow[];
      importId: unknown;
    };
    seen().push(rows);
    if (path === "") importIds.push(importId);
    return HttpResponse.json({ items: rows.map(answer) });
  });

beforeEach(() => {
  compared = [];
  sent = [];
  importIds = [];
  role = "Owner";
  apiWorker.use(
    authenticatedMe(),
    http.get(root, () =>
      HttpResponse.json({
        id: libraryId,
        name: "Ev",
        description: null,
        role,
        createdAt: "2026-12-20T12:00:00Z",
        joinedAt: "2026-12-20T12:00:00Z",
      }),
    ),
    handler("/preview", () => compared),
    handler("", () => sent),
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
const press = (name: string | RegExp) =>
  userEvent.click(screen.getByRole("button", { name }));
const choose = async (chosen: File) => {
  await userEvent.upload(await screen.findByLabelText("Dosyayı seç"), chosen);
};

it("asks, compares, waits for answers and only then adds", async () => {
  await open();
  await choose(file(list));

  expect(await screen.findByText(/Dosyada 3 kitap var/u)).toBeVisible();
  // Categories are seen by others, so none is chosen for the reader.
  const shelf = screen.getByRole("checkbox", { name: /roman/u });
  expect(shelf).not.toBeChecked();
  await userEvent.click(shelf);
  expect(compared).toEqual([]);
  await press("Kütüphaneyle karşılaştır");

  // The doubtful book comes first; it is not among those ready.
  expect(
    await screen.findByText(/2 kitap eklenmeye.*1 kitap önce/u),
  ).toBeVisible();
  const places = Object.fromEntries(
    compared.flat().map((row) => [row.sourceId, row.place]),
  );
  expect(places).toEqual({ "1": "Shelf", "2": "None", "3": "Shelf" });
  expect(
    screen.getByText(/Buradaki: İnce Memed, Yaşar Kemal \(Ev\)/u),
  ).toBeVisible();
  await press("Aynı kitap: İnce Memed");
  expect(await screen.findByText(/3 kitap eklenmeye/u)).toBeVisible();
  await press("Zaten var 1");
  expect(screen.getByText("Tamamlanacak: okuma, puan")).toBeVisible();

  // Each book can still go somewhere else, or be corrected.
  await press("Yeni 2");
  await userEvent.selectOptions(
    screen.getByRole("combobox", { name: "Kürk Mantolu Madonna ne olsun" }),
    "elsewhere",
  );
  await waitFor(() => {
    expect(compared.at(-1)?.[0]?.place).toBe("Archive");
  });
  expect(screen.getByText(/17 May 2024 · 3,25 yıldız/u)).toBeVisible();
  await press("Tutunamayanlar kitabını düzelt");
  const dialog = screen.getByRole("dialog");
  await userEvent.fill(within(dialog).getByLabelText("ISBN"), "123");
  expect(within(dialog).getByRole("button", { name: "Kaydet" })).toBeDisabled();
  await userEvent.fill(within(dialog).getByLabelText("ISBN"), "");
  await userEvent.fill(
    within(dialog).getByLabelText("Başlık"),
    "Tutunamayanlar 1",
  );
  await userEvent.click(within(dialog).getByRole("button", { name: "Kaydet" }));
  expect(await screen.findByText("Tutunamayanlar 1")).toBeVisible();

  await press("Dışarıda 1");
  expect(screen.getByText(/5\. satır: başlığı yok/u)).toBeVisible();
  expect(sent).toEqual([]);
  await press("Kitapları ekle");

  expect(await screen.findByText("Liste aktarıldı.")).toBeVisible();
  expect(screen.getByText("1 kitap eklendi")).toBeVisible();
  expect(screen.getByText("1 kitap Okuyacaklarım listene girdi")).toBeVisible();
  expect(screen.getByText("1 kitabın eksiği tamamlandı")).toBeVisible();
  const rows = sent.flat();
  expect(rows.map(({ sourceId }) => sourceId)).toEqual(["3", "1", "2"]);
  expect(rows[0]?.sameAsCatalogEntryId).toBe(entryId);
  expect(rows[1]).toMatchObject({
    place: "Archive",
    status: "Finished",
    finishedOn: "2024-05-17",
    stars: 3.25,
    categories: ["roman"],
  });
  expect(rows[2]?.book.title).toBe("Tutunamayanlar 1");
});

it("continues where a lost connection stopped it", async () => {
  await open();
  await choose(
    file(
      Array.from(
        { length: 60 },
        (_, index) =>
          `${String(index + 10)},Kitap ${String(index)},A,,,0,,,read,0`,
      ),
    ),
  );
  await userEvent.click(
    await screen.findByRole("button", { name: "Kütüphaneyle karşılaştır" }),
  );
  await screen.findByText(/60 kitap eklenmeye/u);
  let calls = 0;
  apiWorker.use(
    http.post(`${root}/book-imports`, () =>
      ++calls === 2 ? HttpResponse.error() : undefined,
    ),
  );
  await press("Kitapları ekle");
  expect(
    await screen.findByText(/Şimdiye kadar eklenenler duruyor/u),
  ).toBeVisible();
  expect(screen.getByText("Ekleniyor: 25 / 60")).toBeVisible();
  await press("Sürdür");
  expect(await screen.findByText("60 kitap eklendi")).toBeVisible();
  // Nothing that had arrived was sent again.
  expect(new Set(sent.flat().map(({ sourceId }) => sourceId)).size).toBe(60);
  expect(sent.flat()).toHaveLength(60);

  // However many parts it took, it is one import, and it can be undone at once.
  expect(importIds.length).toBeGreaterThan(2);
  expect(new Set(importIds).size).toBe(1);
  const undo = `${root}/book-imports/${String(importIds[0])}/undo`;
  const past = {
    id: importIds[0],
    source: "goodreads",
    createdAt: "2027-01-01T09:00:00Z",
    bookCount: 60,
    undoneAt: null,
    keptCount: null,
  };
  apiWorker.use(
    http.get(undo, () =>
      HttpResponse.json({
        import: past,
        removes: {
          books: 60,
          readings: 60,
          ratings: 0,
          notes: 0,
          toRead: 0,
          categories: 0,
          returnsToList: 0,
        },
        keptCount: 0,
        kept: [],
        confirmationToken: "b".repeat(64),
      }),
    ),
    http.post(undo, () =>
      HttpResponse.json({
        ...past,
        undoneAt: "2027-01-01T09:05:00Z",
        keptCount: 0,
      }),
    ),
  );
  await press("Bu aktarmayı geri al");
  await userEvent.click(
    await screen.findByRole("button", { name: "Kalıcı olarak sil" }),
  );
  expect(await screen.findByText("Aktarma geri alındı.")).toBeVisible();
  expect(screen.queryByText("60 kitap eklendi")).toBeNull();
  expect(
    screen.queryByRole("button", { name: "Bu aktarmayı geri al" }),
  ).toBeNull();
});

it("refuses a wrong file, and people who may not add books", async () => {
  await open();
  await choose(new File(["Ad;Soyad\nA;B"], "adres.csv", { type: "text/csv" }));
  expect(await screen.findByRole("alert")).toHaveTextContent(
    "Goodreads'in verdiği dosya değil",
  );
  cleanup();

  role = "Viewer";
  await open();
  expect(
    await screen.findByText("Bu kütüphaneye kitap ekleyemezsin."),
  ).toBeVisible();
  expect(screen.queryByLabelText("Dosyayı seç")).toBeNull();
});
