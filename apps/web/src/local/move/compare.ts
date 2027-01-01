import type { LocalData } from "../localData";
import { sentId, type MovedKind } from "./moveRecords";
import type { Ask } from "./mover";
import type { Steps } from "./steps";

export type CountedKind =
  | "libraries"
  | "books"
  | "photos"
  | "places"
  | "readings"
  | "sessions"
  | "ratings"
  | "notes"
  | "toRead"
  | "goals"
  | "trash";

export interface ComparedRow {
  readonly what: CountedKind;
  readonly phone: number;
  readonly server: number;
  readonly isRight: boolean;
}

export interface MissingRecord {
  readonly id: string;
  readonly title: string;
  /** Only these of a reading. */
  readonly attempts?: readonly string[];
}

export interface Comparison {
  readonly rows: readonly ComparedRow[];
  readonly missing: readonly MissingRecord[];
  /** Records somebody changed at the server since they were copied. */
  readonly theirs: readonly string[];
  /** Pictures the phone itself cannot read any more. */
  readonly lostPhotos: number;
}

type Item = Readonly<Record<string, unknown>>;
/** A photo is made smaller by whole points, so its shape moves a little. */
const SAME_SHAPE = 0.03;

/** Some at a time: one after the other would take minutes, all at once no less. */
async function forEachOf<T>(
  items: readonly T[],
  work: (item: T) => Promise<void>,
): Promise<void> {
  const rest = [...items];
  await Promise.all(
    Array.from({ length: 4 }, async () => {
      for (let item = rest.shift(); item !== undefined; item = rest.shift())
        await work(item);
    }),
  );
}

async function* pagesOf(ask: Ask, path: string): AsyncGenerator<Item> {
  let cursor: string | null = null;
  do {
    const page: Item = await ask(
      "GET",
      `${path}${path.includes("?") ? "&" : "?"}limit=50${cursor === null ? "" : `&cursor=${encodeURIComponent(cursor)}`}`,
    );
    yield* page.items as readonly Item[];
    cursor = (page.nextCursor as string | null | undefined) ?? null;
  } while (cursor !== null);
}

/**
 * Asks the server for everything this copying sent, and counts both sides. Photos
 * are compared by whether they are there and by their proportions: the server
 * writes them anew, so their bytes differ.
 */
export async function compareWithServer(
  data: LocalData,
  steps: Steps,
  ask: Ask,
): Promise<Comparison> {
  const counts = new Map<CountedKind, { phone: number; server: number }>();
  const wrong = new Set<CountedKind>();
  const missing = new Map<string, MissingRecord>();
  const theirs = new Set<string>();
  const count = (what: CountedKind, isThere: boolean) => {
    const before = counts.get(what) ?? { phone: 0, server: 0 };
    counts.set(what, {
      phone: before.phone + 1,
      server: before.server + (isThere ? 1 : 0),
    });
  };
  /** One record of both sides; `null`: the server does not have it. */
  const compare = (
    what: CountedKind,
    kind: MovedKind,
    record: string,
    title: string,
    there: { readonly isRight: boolean; readonly isOurs: boolean } | null,
  ) => {
    count(what, there?.isRight === true);
    const id = sentId(kind, record);
    if (there?.isRight === true && there.isOurs) return;
    // Another revision than ours: somebody changed it since.
    if (steps.sent(kind, record)?.theirs === true || there?.isOurs === false) {
      theirs.add(id);
      return;
    }
    wrong.add(what);
    missing.set(id, { id, title });
  };
  const titleOf = (workId: string | null) =>
    data.titleOfWork(workId ?? "") ?? "";

  const books = new Map<string, Item>();
  for (const library of data.all("library")) {
    const serverId = steps.sent("library", library.id)?.serverId;
    const ours = new Set<unknown>();
    if (serverId !== undefined) {
      for (const state of ["Active", "Archived"])
        for await (const book of pagesOf(
          ask,
          `/libraries/${serverId}/books?state=${state}`,
        ))
          books.set(String(book.id), book);
      const places = await ask("GET", `/libraries/${serverId}/locations`);
      for (const place of places.items as readonly Item[]) ours.add(place.id);
      // More places than the server lists at once: what it took counts.
      if (places.isTruncated === true)
        for (const sent of data.all("sent"))
          if (sent.kind === "location") ours.add(sent.serverId);
    }
    compare(
      "libraries",
      "library",
      library.id,
      library.name,
      serverId === undefined ? null : { isRight: true, isOurs: true },
    );
    for (const place of data.all("location"))
      if (place.libraryId === library.id) {
        const sent = steps.sent("location", place.id);
        compare(
          "places",
          "location",
          place.id,
          place.name,
          sent?.serverId !== undefined && ours.has(sent.serverId)
            ? { isRight: true, isOurs: true }
            : null,
        );
      }
  }

  for (const book of data.all("book")) {
    const sent = steps.sent("book", book.id);
    const there = books.get(sent?.serverId ?? "");
    compare(
      "books",
      "book",
      book.id,
      book.edition.title,
      there === undefined
        ? null
        : {
            isRight: there.state === book.state,
            isOurs: there.revision === sent?.revision,
          },
    );
  }

  await forEachOf(data.all("book"), async (book) => {
    const cover = data.coverOf(book);
    if (cover === undefined) return;
    const there = books.get(steps.sent("book", book.id)?.serverId ?? "");
    const sent = steps.sent("cover", cover.id);
    const isOurs =
      there === undefined ||
      (there.coverRevision ?? 0) === (sent?.revision ?? 0) ||
      there.coverRevision === null;
    const front =
      cover.front !== null && there?.hasCover === true
        ? await ask(
            "GET",
            `/libraries/${steps.sent("library", book.libraryId)?.serverId ?? ""}/catalog-entries/${String(there.catalogEntryId)}/cover`,
          )
        : null;
    for (const side of ["front", "spine"] as const) {
      const picture = cover[side];
      if (picture === null || steps.lost.has(picture.name)) continue;
      const shape =
        side === "front"
          ? front === null
            ? null
            : Number(front.width) / Number(front.height)
          : ((there?.spineAspect as number | null | undefined) ?? null);
      const own = picture.width / picture.height;
      compare(
        "photos",
        "cover",
        cover.id,
        book.edition.title,
        shape === null && isOurs
          ? null
          : {
              isRight:
                shape !== null && Math.abs(shape - own) <= own * SAME_SHAPE,
              isOurs,
            },
      );
    }
  });

  await forEachOf(data.all("reading"), async (reading) => {
    const sent = steps.sent("reading", reading.id);
    const there =
      sent?.serverId === undefined
        ? null
        : await ask("GET", `/readings/${sent.serverId}`).catch(
            (error: unknown) => {
              if ((error as { status?: unknown }).status === 404) return null;
              throw error;
            },
          );
    const absent: string[] = [];
    for (const attempt of reading.attempts) {
      const found = ((there?.attempts ?? []) as readonly Item[]).find(
        ({ id }) => id === attempt.id,
      );
      const trashed = attempt.trashedAt !== null;
      const isRight =
        found !== undefined &&
        found.status === attempt.status &&
        (found.trashedAt !== null) === trashed;
      count(trashed ? "trash" : "readings", isRight);
      const known = sent?.attempts?.[attempt.id]?.revision;
      const isOurs = (found?.revision ?? known) === known;
      if (!isOurs) theirs.add(sentId("reading", reading.id));
      else if (!isRight) absent.push(attempt.id);
      if (absent.includes(attempt.id))
        wrong.add(trashed ? "trash" : "readings");
    }
    if (absent.length > 0) {
      const id = sentId("reading", reading.id);
      missing.set(id, { id, title: reading.title, attempts: absent });
    }
  });

  const sessions = data
    .all("session")
    .filter(({ endedAt }) => endedAt !== null);
  const rest = new Set(sessions.map(({ id }) => id));
  const found = new Map<unknown, Item>();
  for (const trashed of [false, true])
    if (rest.size > 0)
      for await (const session of pagesOf(
        ask,
        `/reading-sessions?trashed=${String(trashed)}`,
      )) {
        if (rest.delete(String(session.id)))
          found.set(session.id, { ...session, trashed });
        if (rest.size === 0) break;
      }
  for (const session of sessions) {
    const there = found.get(session.id);
    const trashed = session.trashedAt !== null;
    compare(
      trashed ? "trash" : "sessions",
      "session",
      session.id,
      data.readingTitle(session.readingId ?? "") ?? "",
      there === undefined
        ? null
        : {
            isRight: there.trashed === trashed,
            isOurs:
              there.revision === steps.sent("session", session.id)?.revision,
          },
    );
  }

  const ratings = data.all("rating");
  const rated = new Map<unknown, Item>();
  const works = ratings.flatMap(
    ({ id }) => steps.sent("rating", id)?.workId ?? [],
  );
  for (let at = 0; at < works.length; at += 50) {
    const states = await ask(
      "GET",
      `/reading-states?workIds=${works.slice(at, at + 50).join(",")}`,
    );
    for (const state of states.items as readonly Item[])
      if (state.rating !== null) rated.set(state.workId, state.rating as Item);
  }
  for (const rating of ratings) {
    const sent = steps.sent("rating", rating.id);
    const there = rated.get(sent?.workId);
    compare(
      "ratings",
      "rating",
      rating.id,
      titleOf(rating.id),
      there === undefined
        ? null
        : {
            isRight: there.stars === rating.quarterStars / 4,
            isOurs: there.revision === sent?.revision,
          },
    );
  }

  const notes = data.all("note");
  const unseen = new Set(notes.map(({ id }) => id));
  const written = new Map<unknown, Item>();
  if (unseen.size > 0)
    for await (const { note } of pagesOf(ask, "/reading-notes")) {
      const { id } = note as Item;
      if (unseen.delete(String(id))) written.set(id, note as Item);
      if (unseen.size === 0) break;
    }
  for (const note of notes) {
    const there = written.get(note.id);
    compare(
      "notes",
      "note",
      note.id,
      note.title,
      there === undefined
        ? null
        : {
            isRight: there.text === note.text && there.quote === note.quote,
            isOurs: there.revision === steps.sent("note", note.id)?.revision,
          },
    );
  }

  const wanted = data
    .all("wanted")
    .filter(({ takenOffAt }) => takenOffAt === null);
  if (wanted.length > 0) {
    const list = await ask("GET", "/to-read");
    const entries = new Map(
      (list.items as readonly Item[]).map((entry) => [entry.id, entry]),
    );
    for (const entry of wanted) {
      const sent = steps.sent("wanted", entry.id);
      const there = entries.get(sent?.serverId);
      compare(
        "toRead",
        "wanted",
        entry.id,
        entry.title,
        there === undefined
          ? null
          : { isRight: true, isOurs: there.revision === sent?.revision },
      );
    }
  }

  for (const goal of data.all("goal")) {
    if (goal.target === null) continue;
    const there = await ask("GET", `/reading-goals/${String(goal.year)}`);
    const sent = steps.sent("goal", goal.id);
    compare(
      "goals",
      "goal",
      goal.id,
      String(goal.year),
      there.targetBooks === null
        ? null
        : {
            // Where the server's goal was chosen, that one is right.
            isRight: sent === undefined || there.targetBooks === goal.target,
            isOurs:
              sent?.revision === undefined || there.revision === sent.revision,
          },
    );
  }

  const order: readonly CountedKind[] = [
    "libraries",
    "books",
    "photos",
    "places",
    "readings",
    "sessions",
    "ratings",
    "notes",
    "toRead",
    "goals",
    "trash",
  ];
  return {
    rows: order.flatMap((what) => {
      const both = counts.get(what);
      return both === undefined
        ? []
        : [{ what, ...both, isRight: !wrong.has(what) }];
    }),
    missing: [...missing.values()],
    theirs: [...theirs],
    lostPhotos: steps.lost.size,
  };
}

/** What the phone has, for the page that says what will go. */
export function countOnPhone(
  data: LocalData,
): readonly { readonly what: CountedKind; readonly count: number }[] {
  const attempts = data.all("reading").flatMap((reading) => reading.attempts);
  const sessions = data.all("session");
  const counted: Readonly<Record<CountedKind, number>> = {
    libraries: data.all("library").length,
    books: data.all("book").length,
    photos: data
      .all("cover")
      .flatMap(({ front, spine }) => [front, spine])
      .filter((picture) => picture !== null).length,
    places: data.all("location").length,
    readings: attempts.filter(({ trashedAt }) => trashedAt === null).length,
    sessions: sessions.filter(
      ({ trashedAt, endedAt }) => trashedAt === null && endedAt !== null,
    ).length,
    ratings: data.all("rating").length,
    notes: data.all("note").length,
    toRead: data.all("wanted").filter(({ takenOffAt }) => takenOffAt === null)
      .length,
    goals: data.all("goal").filter(({ target }) => target !== null).length,
    trash: [...attempts, ...sessions].filter(
      ({ trashedAt }) => trashedAt !== null,
    ).length,
  };
  return (Object.keys(counted) as CountedKind[])
    .map((what) => ({ what, count: counted[what] }))
    .filter(({ count }) => count > 0);
}
