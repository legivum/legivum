import { createUuidV7 } from "../../offline/uuidV7";
import type {
  LocalData,
  Schemas,
  StoredAttempt,
  StoredNote,
  StoredSession,
} from "../localData";
import type { LocalChange } from "../localStore";
import {
  ABOUT_LIST,
  aboutGoal,
  aboutNote,
  aboutRating,
  aboutReading,
  aboutSession,
} from "./outgoing";

// Turns what the server answered into the phone's own records. A record with a
// waiting change is left alone: the phone knows something newer about it.

const instant = (value: string) => new Date(value).toISOString();
const optionalInstant = (value: string | null | undefined) =>
  value === null || value === undefined ? null : instant(value);

export class Absorber {
  readonly #data: LocalData;
  readonly #isTouched: (about: string) => boolean;

  constructor(data: LocalData, isTouched: (about: string) => boolean) {
    this.#data = data;
    this.#isTouched = isTouched;
  }

  #work(
    workId: string,
    title: string,
    book: Schemas["ReadingBookResponse"] | null | undefined,
    rating: Schemas["WorkRatingResponse"] | null | undefined,
  ): LocalChange[] {
    return [
      this.#data.put("work", { id: workId, title, book: book ?? null }),
      ...this.rating(workId, rating),
    ];
  }

  rating(
    workId: string,
    rating: Schemas["WorkRatingResponse"] | null | undefined,
  ): LocalChange[] {
    if (this.#isTouched(aboutRating(workId))) return [];
    return [
      rating === null || rating === undefined
        ? { collection: "rating", id: workId, body: null }
        : this.#data.put("rating", {
            id: workId,
            quarterStars: Number(rating.stars) * 4,
            revision: Number(rating.revision),
            createdAt: instant(rating.updatedAt),
            updatedAt: instant(rating.updatedAt),
          }),
    ];
  }

  note(
    note: Schemas["ReadingNoteResponse"],
    title = this.#data.get("note", note.id)?.title ??
      this.#data.titleOfWork(note.workId) ??
      "",
  ): LocalChange[] {
    if (this.#isTouched(aboutNote(note.id))) return [];
    return [
      this.#data.put("note", {
        id: note.id,
        workId: note.workId,
        title,
        quote: note.quote,
        text: note.text,
        page: note.page === null ? null : Number(note.page),
        revision: Number(note.revision),
        createdAt: instant(note.createdAt),
        updatedAt: instant(note.updatedAt),
      }),
    ];
  }

  /** Every note on one book. */
  notesOf(
    workId: string,
    { items }: Schemas["BookNotesResponse"],
  ): LocalChange[] {
    return [
      ...items.flatMap((note) => this.note(note)),
      ...this.notesWithout(
        new Set(items.map(({ id }) => id)),
        (note) => note.workId === workId,
      ),
    ];
  }

  notes(items: readonly Schemas["ReadingNoteListItemResponse"][]) {
    return items.flatMap(({ note, title, book }) => [
      // Without its book the phone could not say where the note belongs.
      this.#data.put("work", { id: note.workId, title, book: book ?? null }),
      ...this.note(note, title),
    ]);
  }

  /** The notes among these that the server no longer has. */
  notesWithout(
    shown: ReadonlySet<string>,
    among: (note: StoredNote) => boolean = () => true,
  ): LocalChange[] {
    return this.#data
      .all("note")
      .filter(
        (note) =>
          among(note) &&
          !shown.has(note.id) &&
          !this.#isTouched(aboutNote(note.id)),
      )
      .map(({ id }) => ({ collection: "note", id, body: null }));
  }

  goal(goal: Schemas["YearlyGoalResponse"]): LocalChange[] {
    const year = Number(goal.year);
    const time = this.#data.now().toISOString();
    const known = this.#data.goalOf(year) ?? {
      id: createUuidV7(),
      year,
      target: null,
      revision: null,
      createdAt: time,
      updatedAt: time,
    };
    return [
      this.#data.put("goal", {
        ...known,
        ...(this.#isTouched(aboutGoal(year))
          ? {}
          : {
              target:
                goal.targetBooks === null ? null : Number(goal.targetBooks),
              revision: goal.revision === null ? null : Number(goal.revision),
            }),
        counted: Number(goal.finishedBooks),
      }),
    ];
  }

  /** The whole list of books to read. */
  wanted({ revision, items }: Schemas["ToReadListResponse"]): LocalChange[] {
    if (this.#isTouched(ABOUT_LIST)) return [];
    const shown = new Set(items.map(({ id }) => id));
    const list = this.#data.all("list")[0];
    const time = this.#data.now().toISOString();
    return [
      ...(Number(revision) === 0
        ? []
        : [
            this.#data.put("list", {
              id: list?.id ?? createUuidV7(),
              revision: Number(revision),
              createdAt: list?.createdAt ?? time,
              updatedAt: time,
            }),
          ]),
      ...items.map((item, index) =>
        this.#data.put("wanted", {
          id: item.id,
          workId: item.workId,
          title: item.title,
          author: item.author,
          note: item.note,
          position: index + 1,
          declinedWorkIds:
            this.#data.get("wanted", item.id)?.declinedWorkIds ?? [],
          takenOffAt: null,
          finishedAttemptId: null,
          revision: Number(item.revision),
          createdAt: instant(item.addedAt),
          updatedAt: instant(item.addedAt),
          book: item.book,
          match: item.match,
        }),
      ),
      // With its book the phone can begin to read it, rate it and write on it.
      ...items.flatMap(({ workId, title, book }) =>
        workId === null || book === null
          ? []
          : [
              this.#data.put("work", {
                id: workId,
                title: this.#data.get("work", workId)?.title ?? title,
                book: {
                  libraryId: book.libraryId,
                  copyId: book.copyId,
                  catalogEntryId: book.catalogEntryId,
                  coverDesign: book.coverDesign,
                },
              }),
            ],
      ),
      // What was taken off here can be put back for a while.
      ...this.#data
        .all("wanted")
        .filter(({ id, takenOffAt }) => takenOffAt === null && !shown.has(id))
        .map(({ id }) => ({ collection: "wanted" as const, id, body: null })),
    ];
  }

  /** What finishing a book took off the list, so that it can be put back. */
  takenOff({
    recentlyFinished,
  }: Schemas["ToReadWorksResponse"]): LocalChange[] {
    if (this.#isTouched(ABOUT_LIST)) return [];
    return recentlyFinished.flatMap(({ entryId, attemptId }) => {
      const entry = this.#data.get("wanted", entryId);
      return entry?.takenOffAt !== null
        ? []
        : [
            this.#data.put("wanted", {
              ...entry,
              takenOffAt: this.#data.now().toISOString(),
              finishedAttemptId: attemptId,
            }),
          ];
    });
  }

  attempt(attempt: Schemas["ReadingAttemptResponse"]): StoredAttempt {
    return {
      id: attempt.id,
      editionId: attempt.editionId,
      copyId: attempt.copyId,
      status: attempt.status,
      startedOn: attempt.startedOn,
      finishedOn: attempt.finishedOn,
      finishedYear:
        attempt.finishedYear === null || attempt.finishedYear === undefined
          ? null
          : Number(attempt.finishedYear),
      trashedAt: optionalInstant(attempt.trashedAt),
      revision: Number(attempt.revision),
      createdAt: instant(attempt.createdAt),
      updatedAt: instant(attempt.updatedAt),
      progress: [...attempt.progress]
        .map((item) => ({
          id: item.id,
          ordinal: Number(item.ordinal),
          unit: item.unit,
          value: Number(item.value),
          occurredAt: instant(item.occurredAt),
          recordedAt: instant(item.recordedAt),
        }))
        .sort((a, b) => a.ordinal - b.ordinal),
    };
  }

  /** Everything about one reading. */
  reading(reading: Schemas["ReadingDetailResponse"]): LocalChange[] {
    if (this.#isTouched(aboutReading(reading.id))) return [];
    return [
      ...this.#work(
        reading.workId,
        reading.title,
        reading.book,
        reading.rating,
      ),
      this.#data.put("reading", {
        id: reading.id,
        workId: reading.workId,
        title: reading.title,
        createdAt: instant(reading.createdAt),
        updatedAt: instant(reading.updatedAt),
        attempts: reading.attempts.map((attempt) => this.attempt(attempt)),
      }),
      { collection: "row", id: reading.id, body: null },
    ];
  }

  /** One page of the list; what is older than it is known only as a line. */
  list(items: readonly Schemas["ReadingListItemResponse"][]): LocalChange[] {
    return items.flatMap((item) => {
      if (this.#isTouched(aboutReading(item.id))) return [];
      const whole = this.#data.get("reading", item.id);
      const isCurrent = whole?.updatedAt === instant(item.activityAt);
      return [
        ...this.#work(item.workId, item.title, item.book, item.rating),
        ...(isCurrent
          ? []
          : [
              this.#data.put("row", {
                id: item.id,
                item: { ...item, activityAt: instant(item.activityAt) },
              }),
              { collection: "reading" as const, id: item.id, body: null },
            ]),
      ];
    });
  }

  session(
    session: Schemas["ReadingSessionResponse"],
    isTrashed = false,
  ): StoredSession {
    const startedAt = instant(session.startedAt);
    const endedAt = optionalInstant(session.endedAt);
    const lag = this.#data.get("session", session.id)?.lag;
    return {
      ...(lag === undefined ? {} : { lag }),
      id: session.id,
      readingId: session.readingId,
      startedAt,
      endedAt,
      timeZoneId: session.timeZoneId,
      utcOffsetMinutes: Number(session.utcOffsetMinutes),
      note: session.note,
      source: session.source,
      timesKnown: session.timesKnown,
      // The day it was deleted is not told, and not shown.
      trashedAt: isTrashed ? (endedAt ?? startedAt) : null,
      revision: Number(session.revision),
      createdAt: startedAt,
      updatedAt: endedAt ?? startedAt,
    };
  }

  sessions(
    list: Schemas["ReadingSessionListResponse"],
    scope: {
      readonly readingId: string | null;
      readonly trashed: boolean;
      /** Nothing is missing before or after this page. */
      readonly isWhole: boolean;
    },
  ): LocalChange[] {
    const shown = new Map<string, StoredSession>();
    for (const item of list.items)
      shown.set(item.id, this.session(item, scope.trashed));
    if (list.active !== null)
      shown.set(list.active.id, this.session(list.active));
    const gone = this.#data
      .all("session")
      .filter(
        ({ id, endedAt, trashedAt, readingId }) =>
          !shown.has(id) &&
          (endedAt === null ||
            (scope.isWhole &&
              (trashedAt !== null) === scope.trashed &&
              (scope.readingId === null || scope.readingId === readingId))),
      )
      .map(({ id }) => ({ collection: "session" as const, id, body: null }));
    return [
      ...[...shown.values()].map((session) =>
        this.#data.put("session", session),
      ),
      ...gone,
    ].filter(({ id }) => !this.#isTouched(aboutSession(id)));
  }
}
