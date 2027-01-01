import { sha256Hex } from "../../shared/platform/sha256";
import type {
  LocalData,
  StoredAttempt,
  StoredBook,
  StoredCover,
  StoredReading,
} from "../localData";
import {
  sentId,
  type MovedKind,
  type SentAttempt,
  type Step,
  type StepName,
  type StoredMove,
  type StoredSent,
} from "./moveRecords";

type Fields = Readonly<Record<string, unknown>>;
type Answer = Readonly<Record<string, unknown>>;

/** In this order, as later ones name earlier ones. Photos come last. */
export const KINDS: readonly MovedKind[] = [
  "library",
  "location",
  "book",
  "reading",
  "session",
  "rating",
  "note",
  "wanted",
  "goal",
];

const same = (a: unknown, b: unknown) =>
  JSON.stringify(a) === JSON.stringify(b);

/**
 * What the server lacks of a record. Each answer changes what is known to be
 * there, and the next step follows from that alone: so it does not matter
 * where a copying broke off, or what was changed on the phone since.
 */
export class Steps {
  readonly #data: LocalData;
  readonly #move: () => StoredMove;
  /** Pictures the phone can no longer read. */
  readonly lost = new Set<string>();
  /** How far the server's clock is from this one; it refuses the future. */
  clockDifference = 0;
  #bookOfWork = new Map<string, StoredBook>();

  constructor(data: LocalData, move: () => StoredMove) {
    this.#data = data;
    this.#move = move;
    this.refresh();
  }

  #now = () => new Date(Date.now() + this.clockDifference).toISOString();

  #past(moment: string): string {
    const now = this.#now();
    return moment > now ? now : moment;
  }

  refresh(): void {
    this.#bookOfWork = new Map(
      this.#data.all("book").map((book) => [book.edition.workId, book]),
    );
  }

  sent(kind: MovedKind, record: string): StoredSent | undefined {
    return this.#data.get("sent", sentId(kind, record));
  }

  /** Every record there is something to say about, in the order of sending. */
  records(kind: MovedKind): readonly string[] {
    const ids = this.#present(kind);
    const known = new Set(ids);
    // What is gone from the phone goes from the server too.
    return [
      ...ids,
      ...this.#data
        .all("sent")
        .filter((sent) => sent.kind === kind && !known.has(sent.record))
        .map(({ record }) => record),
    ];
  }

  #present(kind: MovedKind): string[] {
    const oldestFirst = (
      items: readonly { readonly createdAt: string; readonly id: string }[],
    ) =>
      [...items]
        .sort((a, b) =>
          a.createdAt === b.createdAt
            ? a.id < b.id
              ? -1
              : 1
            : a.createdAt < b.createdAt
              ? -1
              : 1,
        )
        .map(({ id }) => id);
    switch (kind) {
      case "library":
      case "book":
      case "note":
      case "goal":
      case "rating":
        return oldestFirst(this.#data.all(kind));
      case "reading":
        return oldestFirst(this.#data.all("reading"));
      case "session":
        return oldestFirst(
          this.#data.all("session").filter(({ endedAt }) => endedAt !== null),
        );
      case "location":
        return [...this.#data.all("location")]
          .sort((a, b) => a.depth - b.depth || a.sortOrder - b.sortOrder)
          .map(({ id }) => id);
      case "wanted":
        return this.#data
          .all("wanted")
          .filter(({ takenOffAt }) => takenOffAt === null)
          .sort((a, b) => a.position - b.position)
          .map(({ id }) => id);
      case "cover":
        return this.#data.all("cover").map(({ id }) => id);
    }
  }

  next(
    kind: MovedKind,
    record: string,
    photos: "with-photos" | "without-photos" = "with-photos",
  ): Step | null {
    const sent = this.sent(kind, record);
    if (sent?.theirs === true) return null;
    const step = this.#next(kind, record, sent, photos);
    return step !== null && isRefused(sent, step) ? null : step;
  }

  #next(
    kind: MovedKind,
    record: string,
    sent: StoredSent | undefined,
    photos: "with-photos" | "without-photos",
  ): Step | null {
    const step = (
      name: StepName,
      method: Step["method"],
      path: string,
      more: Partial<Step> = {},
    ): Step => ({ name, kind, record, method, path, ...more });
    const key = { key: this.#key(`${kind} ${record}`) };

    switch (kind) {
      case "library": {
        const library = this.#data.get("library", record);
        return library === undefined || sent !== undefined
          ? null
          : step("add", "POST", "/libraries", {
              ...key,
              body: {
                name: library.name,
                description: library.description,
                isVisibleOnProfile: library.isVisibleOnProfile,
                phoneCopyId: this.#move().phoneCopyId,
              },
            });
      }
      case "location": {
        const place = this.#data.get("location", record);
        const library = this.sent("library", place?.libraryId ?? "");
        if (place === undefined || sent !== undefined || library === undefined)
          return null;
        const parent = this.sent("location", place.parentLocationId ?? "");
        // Without the place around it, it would stand somewhere else.
        if (place.parentLocationId !== null && parent === undefined)
          return null;
        return step(
          "add",
          "POST",
          `/libraries/${library.serverId ?? ""}/locations`,
          {
            ...key,
            body: {
              parentLocationId: parent?.serverId ?? null,
              name: place.name,
              type: place.type,
              description: place.description,
              sortOrder: place.sortOrder,
            },
          },
        );
      }
      case "book":
        return this.#book(record, sent, step, key);
      case "cover":
        return this.#cover(record, sent, step, photos);
      case "reading":
        return this.#reading(record, sent, step);
      case "session": {
        const session = this.#data.get("session", record);
        if (session === undefined) return null;
        const reading =
          session.readingId === null
            ? undefined
            : this.sent("reading", session.readingId);
        if (session.readingId !== null && reading?.serverId === undefined)
          return null;
        const fields = {
          readingId: reading?.serverId ?? null,
          startedAt: this.#past(session.startedAt),
          endedAt: this.#past(session.endedAt ?? session.startedAt),
          timeZoneId: session.timeZoneId,
          utcOffsetMinutes: session.utcOffsetMinutes,
          note: session.note,
          timesKnown: session.timesKnown,
        };
        const trashed = session.trashedAt !== null;
        const one = `/reading-sessions/${record}`;
        if (sent === undefined)
          return step("add", "POST", "/reading-sessions/completed", {
            body: { sessionId: record, ...fields },
          });
        const expectedRevision = sent.revision;
        const differs = !same(sent.fields, fields);
        if (sent.trashed === true && (!trashed || differs))
          return step("untrash", "POST", `${one}/restore`, {
            body: { expectedRevision },
          });
        if (differs)
          return step("change", "PUT", one, {
            body: { expectedRevision, ...fields },
          });
        return trashed && sent.trashed !== true
          ? step("trash", "POST", `${one}/trash`, {
              body: { expectedRevision },
            })
          : null;
      }
      case "rating": {
        const rating = this.#data.get("rating", record);
        const workId = this.#workId(record) ?? sent?.workId;
        if (workId === undefined) return null;
        const path = `/work-ratings/${workId}`;
        if (rating === undefined)
          return sent === undefined
            ? null
            : step(
                "remove",
                "DELETE",
                `${path}?expectedRevision=${String(sent.revision)}`,
              );
        const stars = rating.quarterStars / 4;
        return sent?.fields?.stars === stars
          ? null
          : step("change", "PUT", path, {
              body: { stars, expectedRevision: sent?.revision ?? null },
            });
      }
      case "note": {
        const note = this.#data.get("note", record);
        const path = `/reading-notes/${record}`;
        if (note === undefined)
          return sent === undefined
            ? null
            : step(
                "remove",
                "DELETE",
                `${path}?expectedRevision=${String(sent.revision)}`,
              );
        const workId = this.#workId(note.workId);
        if (workId === undefined) return null;
        const fields = {
          workId,
          quote: note.quote,
          text: note.text,
          page: note.page,
        };
        return same(sent?.fields, fields)
          ? null
          : step("change", "PUT", path, {
              body: {
                ...fields,
                expectedRevision: sent?.revision ?? null,
                ...(sent === undefined ? { writtenAt: note.createdAt } : {}),
              },
            });
      }
      case "wanted": {
        const entry = this.#data.get("wanted", record);
        const one = `/to-read/entries/${sent?.serverId ?? ""}`;
        if (entry?.takenOffAt !== null)
          return sent === undefined
            ? null
            : step("remove", "POST", `${one}/remove`, {
                body: { expectedRevision: sent.revision },
              });
        if (sent === undefined) {
          const book = this.#sentBook(entry.workId);
          if (entry.workId !== null && book?.entryId === undefined) return null;
          return step("add", "POST", "/to-read/entries", {
            ...key,
            body:
              book === undefined
                ? { title: entry.title, author: entry.author, note: entry.note }
                : {
                    targetKind: "LibraryCatalogEntry",
                    targetId: book.entryId,
                    note: entry.note,
                  },
          });
        }
        // A typed book that was connected to one on the shelf since.
        if (entry.workId !== null && sent.workId === undefined) {
          const book = this.#sentBook(entry.workId);
          return book?.entryId === undefined
            ? null
            : step("details", "PUT", `${one}/book`, {
                body: {
                  targetKind: "LibraryCatalogEntry",
                  targetId: book.entryId,
                  expectedRevision: sent.revision,
                },
              });
        }
        return sent.fields?.note === entry.note
          ? null
          : step("change", "PUT", `${one}/note`, {
              body: { expectedRevision: sent.revision, note: entry.note },
            });
      }
      case "goal": {
        const goal = this.#data.get("goal", record);
        const year = goal?.year ?? Number(sent?.fields?.year);
        const path = `/reading-goals/${String(year)}`;
        if (goal?.target == null)
          return sent === undefined || sent.fields?.target === null
            ? null
            : sent.before == null
              ? step(
                  "remove",
                  "DELETE",
                  `${path}?expectedRevision=${String(sent.revision)}`,
                )
              : null;
        if (this.#move().goals[String(year)] === "server") return null;
        if (sent === undefined) return step("look", "GET", path);
        return sent.fields?.target === goal.target
          ? null
          : step("change", "PUT", path, {
              body: {
                targetBooks: goal.target,
                expectedRevision: sent.revision ?? null,
              },
            });
      }
    }
  }

  #book(
    record: string,
    sent: StoredSent | undefined,
    step: (
      name: StepName,
      method: Step["method"],
      path: string,
      more?: Partial<Step>,
    ) => Step,
    key: Partial<Step>,
  ): Step | null {
    const book = this.#data.get("book", record);
    const library = this.sent("library", book?.libraryId ?? "")?.serverId;
    if (book === undefined || library === undefined) return null;
    const edition = editionOf(book);
    const copy = this.#copyOf(book);
    if (copy === null) return null;
    const root = `/libraries/${library}`;
    if (sent === undefined)
      return step("add", "POST", `${root}/books`, {
        ...key,
        body: {
          ...edition,
          ...copy,
          format: book.edition.format,
          copyMedium: book.medium,
          addedAt: book.createdAt,
        },
      });
    const entry = `${root}/catalog-entries/${sent.entryId ?? ""}`;
    const one = `${root}/copies/${sent.serverId ?? ""}`;
    const expectedRevision = sent.revision;
    if (sent.workId === undefined) return step("look", "GET", entry);
    if (!same(sent.edition, edition))
      return step("details", "PUT", entry, {
        body: { expectedRevision: sent.editionRevision, ...edition },
      });
    const differs = !same(sent.fields, copy);
    // Only a book on the shelf can be changed.
    if (sent.state === "Archived" && (differs || book.state === "Active"))
      return step("restore", "POST", `${one}/restore`, {
        body: { expectedRevision },
      });
    if (differs)
      return step("copy", "PUT", one, {
        // An empty text takes a binding away; without one it would stay.
        body: { expectedRevision, ...copy, binding: copy.binding ?? "" },
      });
    return book.state === "Archived" && sent.state !== "Archived"
      ? step("archive", "POST", `${one}/archive`, {
          body: { expectedRevision },
        })
      : null;
  }

  #cover(
    record: string,
    sent: StoredSent | undefined,
    step: (
      name: StepName,
      method: Step["method"],
      path: string,
      more?: Partial<Step>,
    ) => Step,
    photos: "with-photos" | "without-photos",
  ): Step | null {
    const cover: StoredCover | undefined = this.#data.get("cover", record);
    const book = this.#data
      .all("book")
      .find(({ edition }) => edition.catalogEntryId === record);
    const there = book === undefined ? undefined : this.sent("book", book.id);
    const library = this.sent("library", book?.libraryId ?? "")?.serverId;
    if (
      cover === undefined ||
      there?.entryId === undefined ||
      library === undefined
    )
      return null;
    const revision = sent?.revision ?? 0;
    const path = `/libraries/${library}/catalog-entries/${there.entryId}/cover`;
    const query = `?expectedRevision=${String(revision)}`;
    const key = {
      key: this.#key(`cover ${record} ${String(revision)}`),
    };
    if ((sent?.design ?? null) !== cover.design)
      return step("design", "PUT", `${path}/design${query}`, {
        ...key,
        body: { design: cover.design },
      });
    if (photos === "without-photos") return null;
    for (const side of ["front", "spine"] as const) {
      const name = cover[side]?.name ?? null;
      if ((sent?.[side] ?? null) === name) continue;
      if (name !== null && this.lost.has(name)) continue;
      const one = side === "front" ? path : `${path}/spine`;
      return name === null
        ? step(side, "DELETE", `${one}${query}`, key)
        : step(side, "PUT", `${one}${query}`, {
            key: this.#key(`cover ${record} ${String(revision)} ${name}`),
            picture: name,
          });
    }
    return null;
  }

  #reading(
    record: string,
    sent: StoredSent | undefined,
    step: (
      name: StepName,
      method: Step["method"],
      path: string,
      more?: Partial<Step>,
    ) => Step,
  ): Step | null {
    const reading = this.#data.get("reading", record);
    const book = this.#sentBook(reading?.workId ?? null);
    if (reading === undefined || book?.entryId === undefined) return null;
    for (const attempt of inOrder(reading)) {
      const there = sent?.attempts?.[attempt.id];
      const next = this.#attempt(reading, attempt, there, book);
      if (next === null) continue;
      const { name, method, path, body } = next;
      const found = step(name, method, path, { body, attempt: attempt.id });
      // One the server did not take must not hold up the others.
      if (!isRefused(sent, found)) return found;
    }
    const times = {
      createdAt: reading.createdAt,
      updatedAt: reading.updatedAt,
    };
    return sent?.serverId === undefined || same(sent.times, times)
      ? null
      : step("times", "PUT", `/readings/${sent.serverId}/times`, {
          body: times,
        });
  }

  #attempt(
    reading: StoredReading,
    attempt: StoredAttempt,
    there: SentAttempt | undefined,
    book: StoredSent,
  ): {
    readonly name: StepName;
    readonly method: "POST" | "PUT";
    readonly path: string;
    readonly body: Fields;
  } | null {
    const today = this.#now().slice(0, 10);
    // The server counts days in world time and refuses tomorrow.
    const day = (value: string | null) =>
      value !== null && value > today ? today : value;
    const startedOn = day(attempt.startedOn);
    const finishedOn = day(attempt.finishedOn);
    const { finishedYear, status } = attempt;
    const ended = status === "Completed" || status === "Abandoned";
    const path = `/reading-attempts/${attempt.id}`;
    // One without a first day was finished once and opened again.
    const asFinished = status === "Completed" || (!ended && startedOn === null);
    if (there === undefined)
      return {
        name: "attempt",
        method: "POST",
        path: "/readings",
        body: {
          targetKind: "LibraryCatalogEntry",
          targetId: book.entryId,
          copyId: attempt.copyId === null ? null : book.serverId,
          startedOn,
          status: asFinished ? "Completed" : "Reading",
          finishedOn: asFinished ? finishedOn : null,
          finishedYear: asFinished ? finishedYear : null,
          readingId: reading.id,
          attemptId: attempt.id,
        },
      };
    const expectedRevision = there.revision;
    const trashed = attempt.trashedAt !== null;
    const progress = attempt.progress[there.progress];
    const thereEnded =
      there.status === "Completed" || there.status === "Abandoned";
    const sameDates =
      there.startedOn === startedOn &&
      there.finishedOn === finishedOn &&
      there.finishedYear === finishedYear;
    const differs =
      progress !== undefined || there.status !== status || !sameDates;
    if (there.trashed) {
      return trashed && !differs
        ? null
        : {
            name: "untrash",
            method: "POST",
            path: `${path}/restore`,
            body: { expectedRevision },
          };
    }
    if (progress !== undefined)
      return {
        name: "progress",
        method: "PUT",
        path: `/sync/operations/${this.#key(`progress ${progress.id}`)}/reading-progress`,
        body: {
          readingAttemptId: attempt.id,
          expectedRevision,
          unit: progress.unit,
          value: progress.value,
          observedAt: this.#past(progress.occurredAt),
        },
      };
    if (ended && !thereEnded)
      return {
        name: "status",
        method: "PUT",
        path: `${path}/status`,
        body: { expectedRevision, status, finishedOn },
      };
    if (thereEnded && (ended ? differs : there.startedOn !== startedOn))
      return {
        name: "history",
        method: "POST",
        path: `${path}/history`,
        body: {
          expectedRevision,
          status: ended ? status : there.status,
          startedOn,
          finishedOn: ended ? finishedOn : null,
          finishedYear: ended ? finishedYear : null,
        },
      };
    if (thereEnded && !ended)
      return {
        name: "reopen",
        method: "POST",
        path: `${path}/reopen`,
        body: { expectedRevision },
      };
    if (!ended && there.startedOn !== startedOn)
      // Ended, corrected and opened again on the phone: the same way here.
      return {
        name: "status",
        method: "PUT",
        path: `${path}/status`,
        body: { expectedRevision, status: "Abandoned", finishedOn: null },
      };
    if (there.status !== status)
      return {
        name: "status",
        method: "PUT",
        path: `${path}/status`,
        body: { expectedRevision, status, finishedOn: null },
      };
    return trashed
      ? {
          name: "trash",
          method: "POST",
          path: `${path}/trash`,
          body: { expectedRevision },
        }
      : null;
  }

  /** What the server has after it answered; `null`: nothing any more. */
  apply(step: Step, answer: Answer): StoredSent | null {
    const { kind, record, name } = step;
    const before = this.sent(kind, record);
    const body = step.body ?? {};
    const sent: StoredSent = {
      ...before,
      id: sentId(kind, record),
      kind,
      record,
    };
    const has = (more: Partial<StoredSent>): StoredSent => ({
      ...sent,
      ...more,
    });
    const revision = Number(answer.revision);
    switch (kind) {
      case "library":
      case "location":
        return has({ serverId: String(answer.id) });
      case "book":
        switch (name) {
          case "add": {
            const book = this.#split(body);
            return has({
              serverId: String(answer.id),
              entryId: String(answer.catalogEntryId),
              libraryId: String(answer.libraryId),
              revision: 1,
              fields: book.copy,
              edition: book.edition,
              editionRevision: 1,
              state: "Active",
            });
          }
          case "look":
            return has({ workId: String(answer.workId) });
          case "details":
            return has({
              edition: this.#split(body).edition,
              editionRevision: revision,
            });
          case "copy": {
            const { copy } = this.#split(body);
            return has({
              fields: {
                ...copy,
                binding: copy.binding === "" ? null : copy.binding,
              },
              revision,
            });
          }
          default:
            return has({
              state: name === "archive" ? "Archived" : "Active",
              revision,
            });
        }
      case "cover":
        return has({
          revision,
          ...(name === "design"
            ? { design: (body.design as string | null | undefined) ?? null }
            : { [name]: step.picture ?? null }),
        });
      case "reading":
        return this.#afterReading(step, answer, has, before);
      case "session": {
        if (name === "trash" || name === "untrash")
          return has({ trashed: name === "trash", revision });
        const fields: Record<string, unknown> = { ...body };
        delete fields.sessionId;
        delete fields.expectedRevision;
        // One that an earlier copying brought lies in the trash there since it
        // was taken back, and may say something older.
        const isOld = name === "add" && revision > 1;
        return has({
          fields: isOld ? {} : fields,
          revision,
          ...(name === "add" ? { trashed: isOld } : {}),
        });
      }
      case "rating":
        return name === "remove"
          ? null
          : has({
              fields: { stars: body.stars },
              workId: step.path.slice("/work-ratings/".length),
              revision,
            });
      case "note": {
        if (name === "remove") return null;
        const { workId, quote, text, page } = body;
        return has({ fields: { workId, quote, text, page }, revision });
      }
      case "wanted": {
        if (name === "remove") return null;
        const entry = answer.entry as Answer;
        const workId = entry.workId as string | null;
        return has({
          serverId: String(entry.id),
          revision: Number(entry.revision),
          ...(workId === null ? {} : { workId }),
          ...(name === "details"
            ? {}
            : { fields: { note: body.note ?? null } }),
        });
      }
      case "goal": {
        if (name === "remove") return null;
        const target = answer.targetBooks as number | null;
        const fields = { year: answer.year, target };
        const kept =
          answer.revision === null || answer.revision === undefined
            ? {}
            : { revision };
        return name === "look"
          ? has({
              fields,
              ...kept,
              before: target === null ? null : { target },
            })
          : has({ fields, ...kept });
      }
    }
  }

  #afterReading(
    step: Step,
    answer: Answer,
    has: (more: Partial<StoredSent>) => StoredSent,
    before: StoredSent | undefined,
  ): StoredSent {
    const body = step.body ?? {};
    if (step.name === "times") return has({ times: body });
    const id = step.attempt ?? "";
    const known = before?.attempts ?? {};
    const attempt = known[id];
    const withAttempt = (
      next: SentAttempt,
      more: Partial<StoredSent> = {},
    ): StoredSent => has({ ...more, attempts: { ...known, [id]: next } });
    const told = (item: Answer): SentAttempt => ({
      status: String(item.status),
      startedOn: item.startedOn as string | null,
      finishedOn: item.finishedOn as string | null,
      finishedYear: (item.finishedYear as number | null | undefined) ?? null,
      trashed: item.trashedAt !== null,
      progress: attempt?.progress ?? 0,
      revision: Number(item.revision),
    });
    if (step.name === "attempt") {
      const made = (answer.attempts as readonly Answer[]).find(
        (item) => item.id === id,
      );
      if (made === undefined) throw new Error("The reading was not begun.");
      const difference = Date.parse(String(made.createdAt)) - Date.now();
      // What the way there took is no difference; an old answer neither.
      if (Math.abs(difference) > 30_000) this.clockDifference = difference;
      return withAttempt(told(made), { serverId: String(answer.id) });
    }
    if (step.name === "progress" && attempt !== undefined)
      return withAttempt({
        ...attempt,
        progress: attempt.progress + 1,
        revision: Number(answer.resultingRevision),
      });
    return withAttempt(told(answer));
  }

  /** Covers and spines: how many there are, and how many the server has. */
  photos(): { readonly done: number; readonly all: number } {
    const sides = this.#data.all("cover").flatMap((cover) => {
      const sent = this.sent("cover", cover.id);
      return (["front", "spine"] as const).flatMap((side) =>
        cover[side] === null
          ? []
          : [sent?.theirs === true || sent?.[side] === cover[side].name],
      );
    });
    return { done: sides.filter(Boolean).length, all: sides.length };
  }

  /** The entries of the list in the phone's order, by the server's IDs. */
  listOrder(): readonly string[] {
    return this.#present("wanted").flatMap((record) => {
      const sent = this.sent("wanted", record);
      return sent?.serverId === undefined || sent.theirs === true
        ? []
        : [sent.serverId];
    });
  }

  #sentBook(workId: string | null): StoredSent | undefined {
    const book = this.#bookOfWork.get(workId ?? "");
    return book === undefined ? undefined : this.sent("book", book.id);
  }

  #workId(phoneWorkId: string): string | undefined {
    return this.#sentBook(phoneWorkId)?.workId;
  }

  /** `null` while its place is not at the server. */
  #copyOf(book: StoredBook): CopyFields | null {
    const place = this.sent("location", book.locationId ?? "");
    if (book.locationId !== null && place?.serverId === undefined) return null;
    return {
      locationId: place?.serverId ?? null,
      binding: book.binding,
      condition: book.condition,
      acquiredOn: book.acquiredOn,
      acquisitionSource: book.acquisitionSource,
      note: book.note,
      hideFromPublic: book.hideFromPublic,
    };
  }

  #split(body: Fields): {
    readonly copy: CopyFields;
    readonly edition: Fields;
  } {
    const pick = (names: readonly string[]) =>
      Object.fromEntries(names.map((name) => [name, body[name] ?? null]));
    return {
      copy: {
        ...pick(COPY_FIELDS),
        hideFromPublic: body.hideFromPublic === true,
      } as CopyFields,
      edition: pick(EDITION_FIELDS),
    };
  }

  /**
   * An ID that is the same whenever this copying asks, and another one in the
   * next: a server remembers what it was sent, also what was taken back. In the
   * form of version 7, which the numbers of sync operations need.
   */
  #key(what: string): string {
    const hex = sha256Hex(`${this.#move().phoneCopyId} ${what}`);
    return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-7${hex.slice(13, 16)}-8${hex.slice(17, 20)}-${hex.slice(20, 32)}`;
  }
}

const isRefused = (sent: StoredSent | undefined, step: Step) =>
  sent?.refused !== undefined && fingerprint(step) in sent.refused;

export const fingerprint = (step: Step) =>
  sha256Hex(
    JSON.stringify([step.method, step.path, step.body, step.picture]),
  ).slice(0, 16);

const COPY_FIELDS = [
  "locationId",
  "binding",
  "condition",
  "acquiredOn",
  "acquisitionSource",
  "note",
  "hideFromPublic",
] as const;
type CopyFields = Readonly<
  Record<(typeof COPY_FIELDS)[number], string | boolean | null>
>;

const EDITION_FIELDS = [
  "title",
  "titleLanguage",
  "originalTitle",
  "originalTitleLanguage",
  "subtitle",
  "editionLanguage",
  "publisher",
  "publicationPlace",
  "publicationYear",
  "editionNumber",
  "editionStatement",
  "isbn",
  "pageCount",
  "durationSeconds",
  "authors",
  "translators",
  "seriesTitle",
  "seriesNumber",
  "heightMillimetres",
] as const;

const editionOf = ({ edition }: StoredBook): Fields =>
  Object.fromEntries(
    EDITION_FIELDS.map((name) => [name, edition[name] ?? null]),
  );

/** The open attempt last: the server begins no other beside it. */
const inOrder = ({ attempts }: StoredReading): readonly StoredAttempt[] => {
  const isOpen = ({ status, trashedAt }: StoredAttempt) =>
    trashedAt === null && (status === "Reading" || status === "Paused");
  return [...attempts].sort(
    (a, b) =>
      Number(isOpen(a)) - Number(isOpen(b)) ||
      (a.createdAt < b.createdAt ? -1 : 1),
  );
};
