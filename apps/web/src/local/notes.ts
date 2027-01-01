import {
  bodyOf,
  compare,
  json,
  limitOf,
  nothing,
  pageOf,
  problem,
  type Call,
  type Route,
} from "./http";
import type { LocalData, Schemas, StoredNote } from "./localData";
import {
  InvalidRequest,
  optionalNumber,
  optionalPlainText,
  requiredId,
  revision,
} from "./rules";
import { foldText } from "./searchKey";

const MAXIMUM_QUOTE = 5_000;
const MAXIMUM_TEXT = 10_000;
const MAXIMUM_PAGE = 100_000;
const MAXIMUM_PER_WORK = 1_000;
const MAXIMUM_QUERY = 100;

const missing = () => problem(404, "reading.not_found");
const conflict = (kind: string) => problem(409, `reading.${kind}`);

/** Quotes from books and what the reader wrote about them. */
export function noteRoutes(data: LocalData): readonly Route[] {
  const answerOf = (note: StoredNote): Schemas["ReadingNoteResponse"] => ({
    id: note.id,
    workId: note.workId,
    quote: note.quote,
    text: note.text,
    page: note.page,
    revision: note.revision,
    createdAt: note.createdAt,
    updatedAt: note.updatedAt,
  });

  const ofWork = (workId: string) =>
    data.all("note").filter((note) => note.workId === workId);

  /** In the order of the book; those without a page come last. */
  const ofBook = ({ path }: Call) =>
    json({
      items: ofWork(requiredId(path.work))
        .sort(
          (a, b) =>
            (a.page ?? Infinity) - (b.page ?? Infinity) ||
            compare(a.createdAt, b.createdAt) ||
            compare(a.id, b.id),
        )
        .slice(0, MAXIMUM_PER_WORK)
        .map(answerOf),
    } satisfies Schemas["BookNotesResponse"]);

  const list = (call: Call) => {
    const invalid = "reading.invalid_request";
    const limit = limitOf(call, 20, 50, invalid);
    const query = call.query.get("query") ?? "";
    if (query.length > MAXIMUM_QUERY || query.includes("\0"))
      throw new InvalidRequest();
    const words = foldText(query)
      .split(/\s+/u)
      .filter((word) => word !== "");
    const page = pageOf({
      call,
      limit,
      invalidCursor: invalid,
      descending: true,
      keyOf: (note) => [note.createdAt, note.id],
      items: data.all("note").filter(({ quote, text }) => {
        const said = foldText(`${quote ?? ""}\n${text ?? ""}`);
        return words.every((word) => said.includes(word));
      }),
    });
    return json({
      items: page.items.map((note) => {
        const work = data.workOf(note.workId);
        return {
          note: answerOf(note),
          title: work?.title ?? note.title,
          book: work?.book ?? null,
        };
      }),
      nextCursor: page.nextCursor,
    } satisfies Schemas["ReadingNoteListResponse"]);
  };

  const set = async (call: Call) => {
    const body = await bodyOf<Schemas["SetReadingNoteRequest"]>(call);
    const id = requiredId(call.path.note);
    const workId = requiredId(body.workId);
    const expected =
      body.expectedRevision === null || body.expectedRevision === undefined
        ? undefined
        : revision(body.expectedRevision);
    const said = {
      quote: optionalPlainText(body.quote, MAXIMUM_QUOTE),
      text: optionalPlainText(body.text, MAXIMUM_TEXT),
      page: optionalNumber(body.page, 1, MAXIMUM_PAGE),
    };
    // A page alone says nothing.
    if (said.quote === null && said.text === null) throw new InvalidRequest();
    const before = data.get("note", id);
    if (before !== undefined && before.workId !== workId)
      throw new InvalidRequest();
    // What the reader wrote is already there: nothing to do.
    if (
      before?.quote === said.quote &&
      before.text === said.text &&
      before.page === said.page
    )
      return json(answerOf(before));
    if (before === undefined && expected !== undefined) return missing();
    if (before?.revision !== expected) return conflict("revision_conflict");
    const title = before?.title ?? data.titleOfWork(workId);
    if (title === undefined) return missing();
    if (before === undefined && ofWork(workId).length >= MAXIMUM_PER_WORK)
      return conflict("note_limit_reached");
    const time = data.time(before?.updatedAt);
    const note: StoredNote = {
      id,
      workId,
      title,
      ...said,
      revision: (before?.revision ?? 0) + 1,
      createdAt: before?.createdAt ?? time,
      updatedAt: time,
    };
    await data.save([data.put("note", note)]);
    return json(answerOf(note));
  };

  const remove = async ({ path, query }: Call) => {
    const id = requiredId(path.note);
    const expected = revision(query.get("expectedRevision") ?? undefined);
    const note = data.get("note", id);
    if (note === undefined) return nothing();
    if (note.revision !== expected) return conflict("revision_conflict");
    await data.save([{ collection: "note", id, body: null }]);
    return nothing();
  };

  const invalid = "reading.invalid_request";
  const one = "/reading-notes/:note";
  return [
    {
      method: "GET",
      path: "/works/:work/reading-notes",
      invalid,
      answer: ofBook,
    },
    { method: "GET", path: "/reading-notes", invalid, answer: list },
    { method: "PUT", path: one, invalid, answer: set },
    { method: "DELETE", path: one, invalid, answer: remove },
  ];
}
