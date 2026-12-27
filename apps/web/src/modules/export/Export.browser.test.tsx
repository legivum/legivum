import { cleanup, render, screen } from "@testing-library/react";
import { HttpResponse, http } from "msw";
import { I18nextProvider } from "react-i18next";
import { createMemoryRouter, RouterProvider } from "react-router";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { userEvent } from "vitest/browser";

import { appRoutes } from "../../app/router";
import { createAppI18n } from "../../shared/i18n/i18n";
import { apiWorker } from "../../test/mocks/apiWorker";
import { authenticatedMe } from "../../test/mocks/identityHandlers";

const save = vi.hoisted(() => vi.fn());
vi.mock("../../shared/platform/saveFile", () => ({ saveTextFile: save }));

const at = "2026-12-20T12:00:00Z";
const library = (id: string, name: string, role: string) => ({
  id: `0198ba45-4b40-7d87-b299-5099e34e000${id}`,
  name,
  description: null,
  role,
  createdAt: at,
  joinedAt: at,
});
const workId = "0198ba45-4b40-7d87-b299-5099e34e0b06";
const book = {
  copyId: "0198ba45-4b40-7d87-b299-5099e34e0b04",
  workId,
  title: "Çalıkuşu",
  subtitle: null,
  originalTitle: null,
  authors: ["Reşat Nuri Güntekin"],
  translators: [],
  publisher: "İnkılâp",
  publicationPlace: null,
  publicationYear: 1990,
  editionNumber: 12,
  editionStatement: null,
  seriesTitle: "Bütün eserleri",
  seriesNumber: "1",
  isbn: "9789751026811",
  language: "tr",
  pageCount: 400,
  durationSeconds: null,
  heightMillimetres: 195,
  format: "Print",
  medium: "Physical",
  binding: "Paperback",
  condition: null,
  location: ["Salon", "Üst raf"],
  categories: ["Roman", "Klasik"],
  acquiredOn: "2020-05-04",
  acquisitionSource: null,
  note: "İmzalı; eski",
  state: "Active",
  createdAt: at,
};
const readings = (cursor: string | null) =>
  cursor === null
    ? { items: [reading("Bir", { finishedOn: "2026-02-03" })], nextCursor: "n" }
    : { items: [reading("İki", { finishedYear: 2019 })], nextCursor: null };
const reading = (title: string, change: object) => ({
  readingId: workId,
  title,
  authors: [],
  copyId: null,
  status: "Completed",
  startedOn: null,
  finishedOn: null,
  finishedYear: null,
  latestProgress: { unit: "Page", value: 40 },
  stars: 4.5,
  ...change,
});

async function open() {
  render(
    <I18nextProvider
      i18n={await createAppI18n({ storage: { getItem: () => "tr" } })}
    >
      <RouterProvider
        router={createMemoryRouter(appRoutes, { initialEntries: ["/export"] })}
      />
    </I18nextProvider>,
  );
}
const download = (name: string) =>
  userEvent.click(
    screen.getByRole("button", { name: `${name} dosyasını indir` }),
  );
/** Each row as an object of its cells; none here holds a line break. */
function saved(): Record<string, string>[] {
  const text = String(save.mock.lastCall?.[2]);
  const [header = [], ...rows] = text
    .slice(1, -2)
    .split("\r\n")
    .map((line) =>
      [...line.matchAll(/(?:^|;)(?:"((?:[^"]|"")*)"|([^;]*))/gu)].map(
        (cell) => cell[1] ?? cell[2] ?? "",
      ),
    );
  return rows.map((row) =>
    Object.fromEntries(header.map((name, index) => [name, row[index] ?? ""])),
  );
}

beforeEach(() => {
  save.mockReset().mockResolvedValue(true);
  apiWorker.use(
    authenticatedMe(),
    http.get("/api/v1/libraries", () =>
      HttpResponse.json({
        items: [
          library("1", "Ev", "Owner"),
          library("2", "Komşu", "Viewer"),
          library("3", "Okul", "Admin"),
        ],
        nextCursor: null,
      }),
    ),
    http.get("/api/v1/libraries/:libraryId/book-export", () =>
      HttpResponse.json({ items: [book], nextCursor: null }),
    ),
    http.get("/api/v1/reading-states", () =>
      HttpResponse.json({
        items: [
          {
            workId,
            readingId: null,
            currentStatus: null,
            hasCompleted: true,
            rating: { stars: 4.5, revision: 1, updatedAt: at },
          },
        ],
      }),
    ),
    http.get("/api/v1/reading-export", ({ request }) =>
      HttpResponse.json(
        readings(new URL(request.url).searchParams.get("cursor")),
      ),
    ),
  );
});
afterEach(cleanup);

it("saves the books of a library the reader runs, with their own rating", async () => {
  await open();
  await screen.findByRole("heading", { name: "Ev" });
  expect(screen.getByRole("heading", { name: "Okul" })).toBeVisible();
  expect(screen.queryByText("Komşu")).not.toBeInTheDocument();
  await download("Ev");
  expect(await screen.findByText("Dosya kaydedildi.")).toBeVisible();
  expect(save.mock.lastCall?.[0]).toMatch(
    /^legivum-kitaplar-Ev-\d{4}-\d\d-\d\d\.csv$/u,
  );
  expect(saved()).toEqual([
    expect.objectContaining({
      Başlık: "Çalıkuşu",
      Yayınevi: "İnkılâp",
      ISBN: "978-9751026811",
      Seri: "Bütün eserleri",
      "Boy (cm)": "19,5",
      Biçim: "Basılı",
      Ortam: "Fiziksel",
      Cilt: "Karton kapak",
      Yeri: "Salon / Üst raf",
      Kategoriler: "Roman, Klasik",
      "Okuma durumu": "Tamamlandı",
      Puanım: "4,5",
      "Edinme tarihi": "2020-05-04",
      Not: "İmzalı; eski",
      "Aktif veya arşiv": "Aktif",
    }),
  ]);
});

it("follows every page of the readings", async () => {
  await open();
  await screen.findByRole("heading", { name: "Ev" });
  await download("Okumalar");
  await screen.findByText("Dosya kaydedildi.");
  expect(
    saved().map((row) => [
      row.Başlık,
      row["Bitirme tarihi"],
      row["Son ilerleme"],
    ]),
  ).toEqual([
    ["Bir", "2026-02-03", "Sayfa 40"],
    ["İki", "2019", "Sayfa 40"],
  ]);
});

it("saves nothing when a page is missing, and says nothing when no place was chosen", async () => {
  apiWorker.use(
    http.get("/api/v1/reading-export", ({ request }) =>
      new URL(request.url).searchParams.has("cursor")
        ? HttpResponse.json({}, { status: 500 })
        : HttpResponse.json(readings(null)),
    ),
  );
  await open();
  await screen.findByRole("heading", { name: "Ev" });
  await download("Okumalar");
  expect(await screen.findByText(/hiçbir şey kaydedilmedi/u)).toBeVisible();
  expect(save).not.toHaveBeenCalled();

  save.mockResolvedValue(false);
  await download("Ev");
  await vi.waitFor(() => {
    expect(save).toHaveBeenCalledOnce();
  });
  expect(screen.queryByText("Dosya kaydedildi.")).not.toBeInTheDocument();
});

it("writes reading days by the clock of the place, and notes and the list", async () => {
  const session = {
    id: workId,
    readingId: null,
    readingTitle: "Bir",
    startedAt: "2026-12-20T22:30:00Z",
    endedAt: "2026-12-20T23:15:00Z",
    durationSeconds: 2700,
    timeZoneId: "Europe/Istanbul",
    utcOffsetMinutes: 180,
    note: null,
    source: "Web",
    revision: 1,
    timesKnown: true,
  };
  apiWorker.use(
    http.get("/api/v1/reading-sessions", () =>
      HttpResponse.json({
        active: null,
        items: [session, { ...session, timesKnown: false }],
        nextCursor: null,
      }),
    ),
    http.get("/api/v1/reading-notes", () =>
      HttpResponse.json({
        items: [
          {
            note: {
              id: workId,
              workId,
              quote: "Bir cümle",
              text: null,
              page: 7,
              revision: 1,
              createdAt: at,
              updatedAt: at,
            },
            title: "Bir",
            book: null,
          },
        ],
        nextCursor: null,
      }),
    ),
    http.get("/api/v1/to-read", () =>
      HttpResponse.json({
        revision: 1,
        items: [
          {
            id: workId,
            workId: null,
            title: "Üç",
            author: "Biri",
            note: null,
            addedAt: at,
            revision: 1,
            reading: null,
            book: null,
            match: null,
          },
        ],
      }),
    ),
  );
  await open();
  await screen.findByRole("heading", { name: "Ev" });
  await download("Okuma günleri");
  await vi.waitFor(() => {
    expect(save).toHaveBeenCalledTimes(1);
  });
  expect(
    saved().map((row) => [row.Gün, row.Başlangıç, row.Bitiş, row.Dakika]),
  ).toEqual([
    ["2026-12-21", "01:30", "02:15", "45"],
    ["2026-12-21", "", "", "45"],
  ]);
  await download("Notlar");
  await vi.waitFor(() => {
    expect(save).toHaveBeenCalledTimes(2);
  });
  expect(saved()[0]).toMatchObject({ Sayfa: "7", Alıntı: "Bir cümle" });
  await download("Okuyacaklarım");
  await vi.waitFor(() => {
    expect(save).toHaveBeenCalledTimes(3);
  });
  expect(saved()[0]).toMatchObject({
    Sıra: "1",
    Başlık: "Üç",
    Yazarlar: "Biri",
  });
});
