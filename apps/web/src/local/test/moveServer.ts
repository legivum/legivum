import { LocalBackend } from "../localBackend";
import {
  createMemoryDisk,
  createMemoryStore,
  type LocalChange,
} from "../localStore";

export const MOVE_ORIGIN = "https://server.test";
const ORIGIN = MOVE_ORIGIN;
/** As `fillPhone` takes it. */
export const PICTURE = {
  blob: new Blob([new Uint8Array([0xff, 0xd8]), "a picture"]),
  width: 300,
  height: 450,
};

type Body = Readonly<Record<string, unknown>>;
interface Named {
  readonly id: string;
  readonly revision: number;
}

/**
 * The phone's own rules stand in for the server: they are proven equal to it.
 * What only a server has is made up here, as strict as the real one.
 */
export class MoveTestServer {
  /** How many more requests are answered before the line goes dead. */
  left = Infinity;
  /** The request arrives, but its answer does not. */
  losesNext = false;
  isSignedOut = false;
  asked = 0;
  readonly #marked = new Set<string>();
  readonly backend: LocalBackend;

  readonly #now: () => Date;

  constructor(backend: LocalBackend, now: () => Date) {
    this.backend = backend;
    this.#now = now;
  }

  static async start(now = () => new Date()) {
    const backend = await LocalBackend.open(
      createMemoryStore(createMemoryDisk()),
      now,
    );
    await backend.begin();
    return new MoveTestServer(backend, now);
  }

  readonly fetch: typeof globalThis.fetch = async (input, init) => {
    if (this.left <= 0) throw new TypeError("Failed to fetch");
    this.left -= 1;
    this.asked += 1;
    if (this.isSignedOut) return new Response("{}", { status: 401 });
    const answer = await this.#answer(new Request(input, init));
    answer.headers.set("Date", this.#now().toUTCString());
    if (this.losesNext) {
      this.losesNext = false;
      throw new TypeError("Failed to fetch");
    }
    return answer;
  };

  async #answer(request: Request): Promise<Response> {
    const { data } = this.backend;
    const path = new URL(request.url).pathname.slice("/api/v1".length);
    const [, root, id = "", what, ...rest] = path.split("/");
    if (root === "readings" && what === "times") {
      const reading = data.get("reading", id);
      if (reading === undefined) return new Response("{}", { status: 404 });
      await data.save([
        data.put("reading", {
          ...reading,
          ...((await request.json()) as Body),
        }),
      ]);
      return this.backend.fetch(`${ORIGIN}/api/v1/readings/${id}`);
    }
    if (what === "take-back")
      return this.#takeBack(
        id,
        (await request.json()) as Body,
        rest[0] === "preview",
      );
    // Pictures cannot be drawn here, so an upload is written down as it comes.
    if (
      rest[1] === "cover" &&
      rest[2] !== "design" &&
      request.method === "PUT"
    ) {
      const entry = rest[0] ?? "";
      const cover = data.get("cover", entry) ?? {
        id: entry,
        revision: 0,
        design: null,
        front: null,
        spine: null,
      };
      const expected = new URL(request.url).searchParams.get(
        "expectedRevision",
      );
      if (cover.revision !== Number(expected))
        return Response.json({ code: "x" }, { status: 409 });
      await data.save([
        data.put("cover", {
          ...cover,
          revision: cover.revision + 1,
          [rest[2] === "spine" ? "spine" : "front"]: {
            ...PICTURE,
            name: entry,
          },
        }),
      ]);
      return Response.json({ revision: cover.revision + 1 });
    }
    const body =
      request.method === "POST" && path === "/libraries"
        ? ((await request.clone().json()) as Body)
        : null;
    const answer = await this.backend.fetch(request);
    if (typeof body?.phoneCopyId === "string" && answer.ok)
      this.#marked.add(((await answer.clone().json()) as { id: string }).id);
    return answer;
  }

  async #takeBack(id: string, body: Body, isPreview: boolean) {
    const { data } = this.backend;
    if (data.get("library", id) === undefined)
      return Response.json(
        { code: "legivum.intake.library_not_found" },
        { status: 404 },
      );
    if (!this.#marked.has(id))
      return Response.json({ code: "x" }, { status: 409 });
    const copied = (isPreview ? body : body.copied) as {
      readonly books: readonly (Body & { readonly copyId: string })[];
    };
    const gone: LocalChange[] = [];
    const kept: Body[] = [];
    for (const book of data.booksOf(id)) {
      const named = copied.books.find(({ copyId }) => copyId === book.id);
      const { workId, catalogEntryId } = book.edition;
      const reading = data.all("reading").find((one) => one.workId === workId);
      const sessions = data
        .all("session")
        .filter(
          ({ readingId }) => readingId !== null && readingId === reading?.id,
        );
      const notes = data.all("note").filter((note) => note.workId === workId);
      const entry = data
        .all("wanted")
        .find((one) => one.workId === workId && one.takenOffAt === null);
      const knows = (names: unknown, held: readonly Named[]) =>
        held.every((one) =>
          ((names ?? []) as readonly Named[]).some(
            (name) => name.id === one.id && name.revision === one.revision,
          ),
        );
      const isSame =
        named?.copyRevision === book.revision &&
        named.detailsRevision === book.edition.revision &&
        named.coverRevision ===
          (data.get("cover", catalogEntryId)?.revision ?? 0) &&
        [undefined, named.ratingRevision].includes(
          data.get("rating", workId)?.revision,
        ) &&
        knows(named.attempts, reading?.attempts ?? []) &&
        knows(named.sessions, sessions) &&
        knows(named.notes, notes) &&
        knows([named.toReadEntry ?? {}], entry === undefined ? [] : [entry]);
      if (!isSame) {
        kept.push({ title: book.edition.title, reason: "Details" });
        continue;
      }
      const drop = (
        collection: LocalChange["collection"],
        ids: readonly (string | undefined)[],
      ) => {
        for (const one of ids)
          if (one !== undefined) gone.push({ collection, id: one, body: null });
      };
      drop("book", [book.id]);
      drop("cover", [data.get("cover", catalogEntryId)?.id]);
      drop("rating", [data.get("rating", workId)?.id]);
      drop("reading", [reading?.id]);
      drop(
        "session",
        sessions.map((one) => one.id),
      );
      drop(
        "note",
        notes.map((one) => one.id),
      );
      drop("wanted", [entry?.id]);
    }
    if (kept.length === 0) {
      gone.push({ collection: "library", id, body: null });
      for (const place of data.all("location"))
        if (place.libraryId === id)
          gone.push({ collection: "location", id: place.id, body: null });
    }
    const outcome = {
      removes: {},
      removesLibrary: kept.length === 0,
      libraryStaysBecause: kept.length === 0 ? null : "Books",
      keptCount: kept.length,
      kept,
    };
    if (isPreview)
      return Response.json({ outcome, confirmationToken: String(gone.length) });
    if (body.confirmationToken !== String(gone.length))
      return Response.json({ code: "x" }, { status: 409 });
    await data.save(gone);
    return Response.json(outcome);
  }
}
