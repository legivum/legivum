import type { TFunction } from "i18next";

import type { LegivumApiClient } from "../../shared/api/apiClient";
import type { components } from "../../shared/api/generated/schema";
import { csvStyle, toCsv, type CsvValue } from "./csv";

type Schemas = components["schemas"];

export interface ExportContext {
  readonly client: LegivumApiClient;
  readonly t: TFunction;
  readonly language: string;
}

/** Any page that cannot be read stops the file: half a list looks whole. */
class ExportFailedError extends Error {
  override readonly name = "ExportFailedError";
}

async function readAll<Item>(
  readPage: (cursor: string | undefined) => Promise<
    Readonly<{
      data?: Readonly<{
        items: readonly Item[];
        nextCursor: string | null;
      }>;
    }>
  >,
): Promise<readonly Item[]> {
  const items: Item[] = [];
  let cursor: string | undefined;
  for (;;) {
    const { data } = await readPage(cursor);
    if (data === undefined) throw new ExportFailedError();
    items.push(...data.items);
    if (data.nextCursor === null) return items;
    // A server that repeats itself would never end.
    if (data.nextCursor === cursor) throw new ExportFailedError();
    cursor = data.nextCursor;
  }
}

const from = (cursor: string | undefined) =>
  cursor === undefined ? {} : { cursor };

export async function readOwnLibraries(
  client: LegivumApiClient,
): Promise<readonly Schemas["LibraryListItemResponse"][]> {
  const libraries = await readAll((cursor) =>
    client.GET("/api/v1/libraries", {
      params: { query: { limit: 50, ...from(cursor) } },
    }),
  );
  return libraries.filter(({ role }) => role === "Owner" || role === "Admin");
}

export async function booksFile(
  { client, t, language }: ExportContext,
  libraryId: string,
): Promise<string> {
  const states = new Map<string, Schemas["ReadingStateResponse"]>();
  const books = await readAll(async (cursor) => {
    const page = await client.GET("/api/v1/libraries/{libraryId}/book-export", {
      params: { path: { libraryId }, query: { limit: 50, ...from(cursor) } },
    });
    const works = [...new Set(page.data?.items.map(({ workId }) => workId))];
    if (works.length > 0) {
      const { data } = await client.GET("/api/v1/reading-states", {
        params: { query: { workIds: works.join(",") } },
      });
      if (data === undefined) throw new ExportFailedError();
      for (const state of data.items) states.set(state.workId, state);
    }
    return page;
  });
  return file(t, language, books, [
    ["title", (book) => book.title],
    ["subtitle", (book) => book.subtitle],
    ["authors", (book) => names(book.authors)],
    ["translators", (book) => names(book.translators)],
    ["originalTitle", (book) => book.originalTitle],
    ["publisher", (book) => book.publisher],
    ["place", (book) => book.publicationPlace],
    ["year", (book) => count(book.publicationYear)],
    ["editionNumber", (book) => count(book.editionNumber)],
    ["editionStatement", (book) => book.editionStatement],
    ["series", (book) => book.seriesTitle],
    ["seriesNumber", (book) => book.seriesNumber],
    ["isbn", (book) => isbnText(book.isbn)],
    ["language", (book) => book.language],
    ["pages", (book) => count(book.pageCount)],
    [
      "duration",
      (book) =>
        book.durationSeconds === null
          ? null
          : Math.round(Number(book.durationSeconds) / 60),
    ],
    [
      "height",
      (book) =>
        book.heightMillimetres === null
          ? null
          : Number(book.heightMillimetres) / 10,
    ],
    ["format", (book) => t(`books.formats.${book.format.toLowerCase()}`)],
    ["medium", (book) => t(`books.media.${book.medium.toLowerCase()}`)],
    [
      "binding",
      (book) =>
        book.binding === null ? null : t(`copy.bindings.${book.binding}`),
    ],
    ["condition", (book) => book.condition],
    ["location", (book) => book.location.join(" / ")],
    ["categories", (book) => names(book.categories)],
    ["readingStatus", (book) => readingStatus(t, states.get(book.workId))],
    ["stars", (book) => count(states.get(book.workId)?.rating?.stars)],
    ["acquiredOn", (book) => book.acquiredOn],
    ["acquisitionSource", (book) => book.acquisitionSource],
    ["note", (book) => book.note],
    [
      "state",
      (book) =>
        t(book.state === "Archived" ? "search.archived" : "search.active"),
    ],
    ["addedOn", (book) => day(book.createdAt)],
  ]);
}

export async function readingsFile({
  client,
  t,
  language,
}: ExportContext): Promise<string> {
  const readings = await readAll((cursor) =>
    client.GET("/api/v1/reading-export", {
      params: { query: { limit: 50, ...from(cursor) } },
    }),
  );
  return file(t, language, readings, [
    ["title", (reading) => reading.title],
    ["authors", (reading) => names(reading.authors)],
    ["readingStatus", (reading) => t(`reading.status.${reading.status}`)],
    ["startedOn", (reading) => reading.startedOn],
    // A reader who knows only the year has no day here.
    [
      "finishedOn",
      (reading) => reading.finishedOn ?? count(reading.finishedYear),
    ],
    [
      "progress",
      ({ latestProgress }) =>
        latestProgress === null
          ? null
          : t(`reading.units.value.${latestProgress.unit}`, {
              value: latestProgress.value,
            }),
    ],
    ["stars", (reading) => count(reading.stars)],
  ]);
}

export async function sessionsFile({
  client,
  t,
  language,
}: ExportContext): Promise<string> {
  const sessions = await readAll((cursor) =>
    client.GET("/api/v1/reading-sessions", {
      params: { query: { limit: 50, ...from(cursor) } },
    }),
  );
  return file(t, language, sessions, [
    ["day", (session) => localTime(session.startedAt, session).slice(0, 10)],
    [
      "from",
      (session) =>
        session.timesKnown
          ? localTime(session.startedAt, session).slice(11, 16)
          : null,
    ],
    [
      "until",
      (session) =>
        session.timesKnown && session.endedAt !== null
          ? localTime(session.endedAt, session).slice(11, 16)
          : null,
    ],
    [
      "minutes",
      (session) =>
        session.durationSeconds === null
          ? null
          : Math.round(Number(session.durationSeconds) / 60),
    ],
    ["title", (session) => session.readingTitle],
    ["note", (session) => session.note],
  ]);
}

export async function notesFile({
  client,
  t,
  language,
}: ExportContext): Promise<string> {
  const notes = await readAll((cursor) =>
    client.GET("/api/v1/reading-notes", {
      params: { query: { limit: 50, ...from(cursor) } },
    }),
  );
  return file(t, language, notes, [
    ["title", (item) => item.title],
    ["page", (item) => count(item.note.page)],
    ["quote", (item) => item.note.quote],
    ["thought", (item) => item.note.text],
    ["addedOn", (item) => day(item.note.createdAt)],
  ]);
}

export async function toReadFile({
  client,
  t,
  language,
}: ExportContext): Promise<string> {
  const { data } = await client.GET("/api/v1/to-read");
  if (data === undefined) throw new ExportFailedError();
  return file(
    t,
    language,
    data.items.map((entry, index) => ({ entry, position: index + 1 })),
    [
      ["position", ({ position }) => position],
      ["title", ({ entry }) => entry.title],
      ["authors", ({ entry }) => entry.author],
      ["note", ({ entry }) => entry.note],
      ["addedOn", ({ entry }) => day(entry.addedAt)],
    ],
  );
}

/** "legivum-kitaplar-Ev-2026-12-27.csv" */
export function fileName(name: string, now: Date): string {
  const safe = name
    .replace(/[\\/:*?"<>|\p{Cc}]+/gu, " ")
    .trim()
    .replace(/\s+/gu, "-")
    .slice(0, 80);
  return `legivum-${safe}-${day(now.toISOString())}.csv`;
}

type Column<Row> = readonly [name: string, read: (row: Row) => CsvValue];

function file<Row>(
  t: TFunction,
  language: string,
  rows: readonly Row[],
  columns: readonly Column<Row>[],
): string {
  return toCsv(
    columns.map(([name]) => t(`export.columns.${name}`)),
    rows.map((row) => columns.map(([, read]) => read(row))),
    csvStyle(language),
  );
}

const names = (values: readonly string[]) => values.join(", ");

function count(value: number | string | null | undefined): number | null {
  return value === null || value === undefined ? null : Number(value);
}

// As a bare number, a spreadsheet shows 9,78975E+12.
function isbnText(isbn: string | null): string | null {
  return isbn?.length === 13 ? `${isbn.slice(0, 3)}-${isbn.slice(3)}` : isbn;
}

function readingStatus(
  t: TFunction,
  state: Schemas["ReadingStateResponse"] | undefined,
): string {
  if (state?.currentStatus != null)
    return t(`reading.status.${state.currentStatus}`);
  return t(
    state?.hasCompleted === true
      ? "reading.status.Completed"
      : "search.notStarted",
  );
}

/** The day on this device's clock, as 2026-12-27. */
function day(value: string): string {
  const date = new Date(value);
  return new Date(date.getTime() - date.getTimezoneOffset() * 60_000)
    .toISOString()
    .slice(0, 10);
}

/** The clock where the reader was, whatever this device's zone is now. */
function localTime(
  value: string,
  { utcOffsetMinutes }: Schemas["ReadingSessionResponse"],
): string {
  return new Date(
    new Date(value).getTime() + Number(utcOffsetMinutes) * 60_000,
  ).toISOString();
}
