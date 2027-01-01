import { bodyOf, compare, json, problem, type Call, type Route } from "./http";
import type {
  LocalData,
  Schemas,
  StoredBook,
  StoredList,
  StoredWanted,
} from "./localData";
import type { LocalChange } from "./localStore";
import { openAttemptOf } from "./reading";
import {
  InvalidRequest,
  oneOf,
  optionalPlainText,
  requiredId,
  trimmedText,
} from "./rules";
import { foldText } from "./searchKey";

const MAXIMUM_TITLE = 500;
const MAXIMUM_AUTHOR = 300;
const MAXIMUM_NOTE = 500;
const MAXIMUM_DECLINED = 50;
const MAXIMUM_RECENT = 10;
/** How long an entry taken off can be put back; later it is deleted. */
const UNDO_MILLISECONDS = 30 * 24 * 60 * 60 * 1000;

const missing = () => problem(404, "planning.not_found");
const conflict = (kind: string) => problem(409, `planning.${kind}`);

function line(value: unknown, maximum: number): string | null {
  const known = trimmedText(value, maximum);
  if (known !== null && /[\r\n]/u.test(known)) throw new InvalidRequest();
  return known;
}

/** The authors as one line: as many whole names as fit. */
function joinAuthors(authors: readonly string[]): string | null {
  let joined: string | null = null;
  for (const author of authors) {
    const next: string = joined === null ? author : `${joined}, ${author}`;
    if (Array.from(next).length > MAXIMUM_AUTHOR) break;
    joined = next;
  }
  return joined;
}

interface ListState {
  readonly list: StoredList;
  /** What is on the list, in its order. */
  readonly order: readonly StoredWanted[];
}

export function createToRead(data: LocalData): {
  readonly routes: readonly Route[];
  readonly onFinished: (
    workId: string,
    attemptId: string,
    time: string,
  ) => readonly LocalChange[];
} {
  const inOrder = () =>
    data
      .all("wanted")
      .filter((entry) => entry.takenOffAt === null)
      .sort((a, b) => a.position - b.position || compare(a.id, b.id));

  const matchOf = (
    entry: StoredWanted,
    listed: ReadonlySet<string | null>,
  ): Schemas["ToReadMatchResponse"] | null => {
    if (entry.workId !== null) return null;
    if (entry.match !== undefined)
      return entry.match === null ||
        listed.has(entry.match.workId) ||
        entry.declinedWorkIds.includes(entry.match.workId)
        ? null
        : entry.match;
    const title = foldText(entry.title);
    const author = entry.author === null ? null : foldText(entry.author);
    const isBy = ({ edition }: StoredBook) =>
      author !== null &&
      edition.authors.some((name) => foldText(name).includes(author));
    const [book] = data
      .all("book")
      .filter(
        ({ state, edition }) =>
          state === "Active" &&
          !listed.has(edition.workId) &&
          !entry.declinedWorkIds.includes(edition.workId) &&
          (foldText(edition.title) === title ||
            foldText(edition.originalTitle ?? "") === title),
      )
      .sort(
        (a, b) =>
          Number(isBy(b)) - Number(isBy(a)) ||
          compare(b.createdAt, a.createdAt) ||
          compare(b.id, a.id),
      );
    return book === undefined
      ? null
      : {
          workId: book.edition.workId,
          libraryId: book.libraryId,
          libraryName: data.get("library", book.libraryId)?.name ?? "",
          copyId: book.id,
          catalogEntryId: book.edition.catalogEntryId,
          title: book.edition.title,
          authors: book.edition.authors,
        };
  };

  const answerOf = (
    entry: StoredWanted,
    order: readonly StoredWanted[],
  ): Schemas["ToReadEntryResponse"] => {
    const book =
      entry.workId === null ? undefined : data.bookOfWork(entry.workId);
    const cover = book === undefined ? undefined : data.coverOf(book);
    const reading =
      entry.workId === null
        ? undefined
        : data.all("reading").find(({ workId }) => workId === entry.workId);
    const open = openAttemptOf(reading);
    const row =
      entry.workId === null
        ? undefined
        : data.all("row").find(({ item }) => item.workId === entry.workId);
    const current = open?.status ?? row?.item.currentAttempt?.status;
    const status =
      current === "Reading" || current === "Paused" ? current : undefined;
    return {
      id: entry.id,
      workId: entry.workId,
      title: entry.title,
      author: entry.author,
      note: entry.note,
      addedAt: entry.createdAt,
      revision: entry.revision,
      reading:
        status === undefined
          ? null
          : { readingId: reading?.id ?? row?.id ?? "", status },
      book:
        book === undefined
          ? (entry.book ?? null)
          : {
              libraryId: book.libraryId,
              copyId: book.id,
              catalogEntryId: book.edition.catalogEntryId,
              coverDesign: cover?.design ?? null,
              hasCover: (cover?.front ?? null) !== null,
              coverRevision: cover?.revision ?? 0,
            },
      match: matchOf(entry, new Set(order.map(({ workId }) => workId))),
    };
  };

  const read = () => {
    const order = inOrder();
    return json({
      revision: data.all("list")[0]?.revision ?? 0,
      items: order.map((entry) => answerOf(entry, order)),
    } satisfies Schemas["ToReadListResponse"]);
  };

  const works = () => {
    const since = new Date(data.now().getTime() - UNDO_MILLISECONDS);
    return json({
      works: inOrder().flatMap(({ workId, id, revision: entryRevision }) =>
        workId === null ? [] : [{ workId, entryId: id, entryRevision }],
      ),
      recentlyFinished: data
        .all("wanted")
        .flatMap(({ id, finishedAttemptId, takenOffAt, title }) =>
          finishedAttemptId !== null &&
          takenOffAt !== null &&
          takenOffAt >= since.toISOString()
            ? [{ takenOffAt, entryId: id, attemptId: finishedAttemptId, title }]
            : [],
        )
        .sort((a, b) => compare(b.takenOffAt, a.takenOffAt))
        .slice(0, MAXIMUM_RECENT)
        .map(({ entryId, attemptId, title }) => ({
          entryId,
          attemptId,
          title,
        })),
    } satisfies Schemas["ToReadWorksResponse"]);
  };

  const stateOf = (time: string): ListState => ({
    list: data.all("list")[0] ?? {
      id: data.newId(),
      revision: 1,
      createdAt: time,
      updatedAt: time,
    },
    order: inOrder(),
  });

  /** The list with its next revision, and the entries whose place changed. */
  const advanced = (
    { list }: ListState,
    time: string,
    order: readonly StoredWanted[],
  ): LocalChange[] => [
    data.put("list", {
      ...list,
      revision: list.revision + 1,
      updatedAt: time,
    }),
    ...order.map((entry) => data.put("wanted", entry)),
  ];

  const numbered = (order: readonly StoredWanted[]) =>
    order.map((entry, index) => ({ ...entry, position: index + 1 }));

  const changed = (
    entry: StoredWanted,
    time: string,
    changes: Partial<StoredWanted>,
  ): StoredWanted => ({
    ...entry,
    ...changes,
    revision: entry.revision + 1,
    updatedAt: time,
  });

  const keep = async (changes: readonly LocalChange[]) => {
    const expired = new Date(
      data.now().getTime() - UNDO_MILLISECONDS,
    ).toISOString();
    await data.save([
      ...changes,
      ...data
        .all("wanted")
        .filter(({ takenOffAt }) => takenOffAt !== null && takenOffAt < expired)
        .map(({ id }) => ({ collection: "wanted" as const, id, body: null })),
    ]);
  };

  const answerChange = (id: string, status = 200) => {
    const entry = data.get("wanted", id);
    return entry === undefined
      ? missing()
      : json(
          {
            listRevision: data.all("list")[0]?.revision ?? 0,
            entry: answerOf(entry, inOrder()),
          } satisfies Schemas["ToReadChangeResponse"],
          status,
        );
  };

  /** A book of which a server told something before. */
  const toldBook = (catalogEntryId: string) => {
    const match = inOrder().find(
      (entry) => entry.match?.catalogEntryId === catalogEntryId,
    )?.match;
    const work = data
      .all("work")
      .find((known) => known.book?.catalogEntryId === catalogEntryId);
    const book = match ?? work?.book;
    return book === undefined || book === null
      ? undefined
      : {
          workId: match?.workId ?? work?.id ?? null,
          title: match?.title ?? work?.title ?? "",
          author: joinAuthors(match?.authors ?? []),
          book: {
            libraryId: book.libraryId,
            copyId: book.copyId,
            catalogEntryId,
            coverDesign: work?.book?.coverDesign ?? null,
            hasCover: false,
            coverRevision: 0,
          },
        };
  };

  const knownBook = (
    kind: unknown,
    target: unknown,
  ): Pick<StoredWanted, "workId" | "title" | "author" | "book"> | undefined => {
    const shared =
      oneOf(kind, ["LibraryCatalogEntry", "SharedEdition"]) === "SharedEdition";
    const entryId = requiredId(target);
    const book = shared
      ? undefined
      : data
          .all("book")
          .find(({ edition }) => edition.catalogEntryId === entryId);
    if (shared) return undefined;
    return book === undefined
      ? toldBook(entryId)
      : {
          workId: book.edition.workId,
          title: book.edition.title,
          author: joinAuthors(book.edition.authors),
        };
  };

  const add = async (call: Call) => {
    const body = await bodyOf<Schemas["AddToReadEntryRequest"]>(call);
    const note = optionalPlainText(body.note, MAXIMUM_NOTE);
    const byName =
      (body.targetKind ?? null) === null && (body.targetId ?? null) === null;
    if (
      !byName &&
      ((body.title ?? null) !== null || (body.author ?? null) !== null)
    )
      throw new InvalidRequest();
    const typed = byName ? line(body.title, MAXIMUM_TITLE) : null;
    if (byName && typed === null) throw new InvalidRequest();
    const book = byName
      ? {
          workId: null,
          title: typed ?? "",
          author: line(body.author, MAXIMUM_AUTHOR),
        }
      : knownBook(body.targetKind, body.targetId);
    if (book === undefined) return missing();
    const replay = data.replay(call, [
      body.targetId ?? null,
      ...(byName ? [book.title, book.author] : []),
      note,
    ]);
    if (!replay.same) return conflict("idempotency_conflict");
    if (replay.result !== undefined) return answerChange(replay.result);
    const time = data.time();
    const state = stateOf(time);
    const listed =
      book.workId === null
        ? undefined
        : state.order.find(({ workId }) => workId === book.workId);
    if (listed !== undefined) return answerChange(listed.id);
    const entry: StoredWanted = {
      id: data.newId(),
      ...book,
      note,
      position: (state.order.at(-1)?.position ?? 0) + 1,
      declinedWorkIds: [],
      takenOffAt: null,
      finishedAttemptId: null,
      revision: 1,
      createdAt: time,
      updatedAt: time,
    };
    await keep([...advanced(state, time, [entry]), replay.done(entry.id)]);
    return answerChange(entry.id, 201);
  };

  const changeNote = async (call: Call) => {
    const body = await bodyOf<Schemas["ChangeToReadNoteRequest"]>(call);
    const entry = data.get("wanted", call.path.entry);
    if (entry?.takenOffAt !== null) return missing();
    const note = optionalPlainText(body.note, MAXIMUM_NOTE);
    if (note === entry.note) return answerChange(entry.id);
    if (entry.revision !== Number(body.expectedRevision))
      return conflict("revision_conflict");
    const time = data.time(entry.updatedAt);
    await keep([data.put("wanted", changed(entry, time, { note }))]);
    return answerChange(entry.id);
  };

  const move = async (call: Call) => {
    const body = await bodyOf<Schemas["MoveToReadEntryRequest"]>(call);
    const entry = data.get("wanted", call.path.entry);
    if (entry?.takenOffAt !== null) return missing();
    const after = body.afterEntryId ?? null;
    const time = data.time();
    const state = stateOf(time);
    const from = state.order.indexOf(entry);
    if (state.list.revision !== Number(body.expectedListRevision))
      return (state.order[from - 1]?.id ?? null) === after
        ? answerChange(entry.id)
        : conflict("revision_conflict");
    const order = state.order.filter((item) => item !== entry);
    const to =
      after === null ? 0 : order.findIndex(({ id }) => id === after) + 1;
    if (after !== null && to === 0) throw new InvalidRequest();
    if (to !== from) {
      order.splice(to, 0, entry);
      await keep(advanced(state, time, numbered(order)));
    }
    return answerChange(entry.id);
  };

  const takeOff = (
    entry: StoredWanted,
    time: string,
    finishedAttemptId: string | null,
  ) =>
    advanced(stateOf(time), time, [
      changed(entry, time, { takenOffAt: time, finishedAttemptId }),
    ]);

  const remove = async (call: Call) => {
    const body = await bodyOf<Schemas["RemoveToReadEntryRequest"]>(call);
    const entry = data.get("wanted", call.path.entry);
    if (entry === undefined) return missing();
    if (entry.takenOffAt !== null) return answerChange(entry.id);
    if (entry.revision !== Number(body.expectedRevision))
      return conflict("revision_conflict");
    await keep(takeOff(entry, data.time(entry.updatedAt), null));
    return answerChange(entry.id);
  };

  const putBack = async ({ path }: Call) => {
    const entry = data.get("wanted", path.entry);
    const time = data.time(entry?.updatedAt);
    if (
      entry === undefined ||
      (entry.takenOffAt !== null &&
        Date.parse(entry.takenOffAt) < Date.parse(time) - UNDO_MILLISECONDS)
    )
      return missing();
    if (entry.takenOffAt === null) return answerChange(entry.id);
    const state = stateOf(time);
    if (
      entry.workId !== null &&
      state.order.some(({ workId }) => workId === entry.workId)
    )
      return conflict("already_listed");
    // To the place it had, before whatever took it.
    const order = [...state.order];
    const to = order.findIndex(({ position }) => position >= entry.position);
    order.splice(
      to < 0 ? order.length : to,
      0,
      changed(entry, time, { takenOffAt: null, finishedAttemptId: null }),
    );
    await keep(advanced(state, time, numbered(order)));
    return answerChange(entry.id);
  };

  const connect = async (call: Call) => {
    const body = await bodyOf<Schemas["ConnectToReadEntryRequest"]>(call);
    const book = knownBook(body.targetKind, body.targetId);
    const entry = data.get("wanted", call.path.entry);
    if (book === undefined || entry?.takenOffAt !== null) return missing();
    if (entry.workId !== null)
      return entry.workId === book.workId
        ? answerChange(entry.id)
        : conflict("state_conflict");
    if (entry.revision !== Number(body.expectedRevision))
      return conflict("revision_conflict");
    if (inOrder().some(({ workId }) => workId === book.workId))
      return conflict("already_listed");
    const time = data.time(entry.updatedAt);
    await keep([
      data.put(
        "wanted",
        changed(entry, time, { ...book, declinedWorkIds: [] }),
      ),
    ]);
    return answerChange(entry.id);
  };

  const decline = async (call: Call) => {
    const body = await bodyOf<Schemas["DeclineToReadMatchRequest"]>(call);
    const entry = data.get("wanted", call.path.entry);
    if (entry?.takenOffAt !== null) return missing();
    const workId = requiredId(body.workId);
    if (entry.workId === null && !entry.declinedWorkIds.includes(workId)) {
      const time = data.time(entry.updatedAt);
      const declinedWorkIds = [
        ...entry.declinedWorkIds.slice(1 - MAXIMUM_DECLINED),
        workId,
      ];
      await keep([
        data.put("wanted", changed(entry, time, { declinedWorkIds })),
      ]);
    }
    return answerChange(entry.id);
  };

  const invalid = "planning.invalid_request";
  const one = "/to-read/entries/:entry";
  const change = (
    method: "PUT" | "POST",
    what: string,
    answer: Route["answer"],
  ): Route => ({ method, path: `${one}/${what}`, invalid, answer });
  return {
    routes: [
      { method: "GET", path: "/to-read", answer: read },
      { method: "GET", path: "/to-read/works", answer: works },
      { method: "POST", path: "/to-read/entries", invalid, answer: add },
      change("PUT", "note", changeNote),
      change("PUT", "position", move),
      change("PUT", "book", connect),
      change("POST", "decline-match", decline),
      change("POST", "remove", remove),
      change("POST", "restore", putBack),
    ],
    onFinished: (workId, attemptId, time) => {
      const entry = inOrder().find((item) => item.workId === workId);
      return entry === undefined ? [] : takeOff(entry, time, attemptId);
    },
  };
}
