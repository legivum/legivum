import type {
  LocalData,
  Schemas,
  StoredAttempt,
  StoredSession,
} from "../localData";
import type { LocalChange } from "../localStore";
import { aboutReading, aboutSession } from "./outgoing";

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
