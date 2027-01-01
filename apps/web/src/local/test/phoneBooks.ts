import { createRandomId } from "../../shared/platform/randomId";
import type { LocalBackend } from "../localBackend";
import type { StoredCover } from "../localData";

type Body = Readonly<Record<string, unknown>>;

/** Sends a request of the app; anything but success is a mistake of the test. */
export const askerOf =
  (fetch: typeof globalThis.fetch, origin = "https://localhost") =>
  async (method: string, path: string, body?: Body): Promise<Body> => {
    const response = await fetch(`${origin}/api/v1${path}`, {
      method,
      ...(body === undefined ? {} : { body: JSON.stringify(body) }),
      headers: {
        "Content-Type": "application/json",
        "Idempotency-Key": createRandomId(),
      },
    });
    const text = await response.text();
    if (!response.ok)
      throw new Error(
        `${method} ${path}: ${response.status.toString()} ${text}`,
      );
    return text === "" ? {} : (JSON.parse(text) as Body);
  };

/**
 * Fills a phone with invented books and one of everything that can be said
 * about them: places in places, archived books, readings of every kind, things
 * in the trash, sessions, stars, notes, the list, goals, covers and spines.
 */
export async function fillPhone(
  backend: LocalBackend,
  {
    books,
    picture,
    goal = 24,
  }: {
    readonly books: number;
    readonly picture?: (
      index: number,
      side: "front" | "spine",
    ) => {
      readonly blob: Blob;
      readonly width: number;
      readonly height: number;
    };
    readonly goal?: number;
  },
): Promise<void> {
  await backend.begin();
  const ask = askerOf(backend.fetch);
  const libraries = [];
  for (const name of ["Ev", "Yazlık"])
    libraries.push(
      await ask("POST", "/libraries", {
        name,
        description: name === "Ev" ? "Invented books" : null,
        isVisibleOnProfile: false,
      }),
    );
  const places: Body[][] = [];
  for (const library of libraries) {
    const made: Body[] = [];
    for (const [name, inside] of [
      ["Salon", null],
      ["Kitaplık", 0],
      ["Üst raf", 1],
    ] as const)
      made.push(
        await ask("POST", `/libraries/${String(library.id)}/locations`, {
          name,
          parentLocationId: inside === null ? null : made[inside]?.id,
        }),
      );
    places.push(made);
  }
  for (let index = 0; index < books; index += 1) {
    const home = index % 5 === 4 ? 1 : 0;
    const libraryId = String(libraries[home]?.id);
    const number = (index + 1).toString().padStart(3, "0");
    const added = await ask("POST", `/libraries/${libraryId}/books`, {
      title: `Uydurma Kitap ${number}`,
      authors: [`Yazar ${String(index % 40)}`],
      translators: index % 7 === 0 ? ["Bir Çevirmen"] : [],
      publisher: index % 3 === 0 ? "Deneme Yayınları" : null,
      publicationYear: 1950 + (index % 70),
      pageCount: 100 + index,
      format: "Print",
      copyMedium: "Physical",
      hideFromPublic: index % 11 === 0,
      locationId: index % 4 === 0 ? null : places[home]?.[index % 3]?.id,
      binding: index % 2 === 0 ? "Paperback" : null,
      note: index % 9 === 0 ? "Kapağı yıpranmış" : null,
      seriesTitle: index % 10 === 0 ? "Bir dizi" : null,
      seriesNumber: index % 10 === 0 ? number : null,
    });
    const one = `/libraries/${libraryId}/copies/${String(added.id)}`;
    const entry = `/libraries/${libraryId}/catalog-entries/${String(added.catalogEntryId)}`;
    const { workId } = await ask("GET", entry);
    const start = (body: Body) =>
      ask("POST", "/readings", {
        targetKind: "LibraryCatalogEntry",
        targetId: added.catalogEntryId,
        copyId: added.id,
        ...body,
      });
    const attemptOf = (reading: Body) =>
      (reading.attempts as readonly Body[]).at(-1) ?? {};
    const on = (attempt: Body, what: string, body: Body, method = "POST") =>
      ask(method, `/reading-attempts/${String(attempt.id)}/${what}`, {
        expectedRevision: attempt.revision,
        ...body,
      });
    if (index % 6 === 0) {
      const reading = await start({
        status: "Completed",
        ...(index % 12 === 0
          ? { finishedYear: 2019 }
          : { startedOn: "2024-02-01", finishedOn: "2024-03-02" }),
      });
      if (index % 18 === 0) await on(attemptOf(reading), "trash", {});
    }
    if (index % 8 === 1) {
      let attempt = attemptOf(await start({ startedOn: "2025-05-01" }));
      for (const value of [12, 28])
        attempt = {
          ...attempt,
          revision: (
            await on(attempt, "progress", {
              unit: "Page",
              value,
              occurredAt: `2025-05-${value.toString()}T18:00:00.000Z`,
            })
          ).revision,
        };
      if (index % 16 === 1)
        attempt = await on(attempt, "status", { status: "Paused" }, "PUT");
      if (index % 24 === 9) {
        attempt = await on(
          attempt,
          "status",
          { status: "Abandoned", finishedOn: "2025-06-01" },
          "PUT",
        );
        await on(attempt, "history", {
          status: "Abandoned",
          startedOn: null,
          finishedOn: null,
          finishedYear: null,
        });
      }
      const { items } = await ask("GET", "/readings?limit=50");
      const reading = (items as readonly Body[]).find(
        (item) => item.workId === workId,
      );
      const session = await ask("POST", "/reading-sessions/completed", {
        sessionId: createRandomId(),
        readingId: reading?.id,
        startedAt: "2025-05-02T18:00:00.000Z",
        endedAt: "2025-05-02T18:40:00.000Z",
        timeZoneId: "Europe/Istanbul",
        utcOffsetMinutes: 180,
        timesKnown: true,
      });
      if (index % 40 === 1)
        await ask("POST", `/reading-sessions/${String(session.id)}/trash`, {
          expectedRevision: session.revision,
        });
    }
    if (index % 4 === 0)
      await ask("PUT", `/work-ratings/${String(workId)}`, {
        stars: 1 + (index % 16) / 4,
      });
    if (index % 9 === 0)
      await ask("PUT", `/reading-notes/${createRandomId()}`, {
        workId,
        text: `Not ${number}`,
        quote: index % 18 === 0 ? "Uydurma bir alıntı" : null,
        page: 7,
      });
    if (index % 10 === 3)
      await ask("POST", "/to-read/entries", {
        targetKind: "LibraryCatalogEntry",
        targetId: added.catalogEntryId,
        note: index % 20 === 3 ? "Yazın" : null,
      });
    if (index % 13 === 5)
      await ask("POST", `${one}/archive`, { expectedRevision: 1 });
    if (index % 15 === 2)
      await ask("PUT", `${entry}/cover/design?expectedRevision=0`, {
        design: "rules:5",
      });
    if (picture !== undefined) {
      const { data } = backend;
      const id = String(added.catalogEntryId);
      const cover: StoredCover = data.get("cover", id) ?? {
        id,
        revision: 0,
        design: null,
        front: null,
        spine: null,
      };
      const keep = async (side: "front" | "spine") => {
        const { blob, width, height } = picture(index, side);
        const name = data.newId();
        await data.store.writePicture(name, blob);
        return { name, width, height };
      };
      const front = await keep("front");
      const spine = index % 3 === 0 ? await keep("spine") : null;
      await data.save([
        data.put("cover", {
          ...cover,
          revision: cover.revision + 1,
          front,
          spine,
        }),
      ]);
    }
  }
  for (const title of ["Alınacak bir kitap", "Arkadaşın önerdiği"])
    await ask("POST", "/to-read/entries", { title, author: "Birisi" });
  await ask("POST", "/reading-sessions/completed", {
    sessionId: createRandomId(),
    readingId: null,
    startedAt: "2025-05-03T18:00:00.000Z",
    endedAt: "2025-05-03T18:20:00.000Z",
    timeZoneId: "Europe/Istanbul",
    utcOffsetMinutes: 180,
    timesKnown: true,
  });
  await ask("PUT", `/reading-goals/${String(new Date().getFullYear())}`, {
    targetBooks: goal,
  });
}
