import { bodyOf, compare, json, problem, type Call, type Route } from "./http";
import type { LocalData, Schemas, StoredLibrary } from "./localData";
import { optionalText, requiredLine } from "./rules";

export const libraryMissing = () => problem(404, "libraries.not_found");

export function libraryRoutes(data: LocalData): readonly Route[] {
  const item = (
    library: StoredLibrary,
  ): Schemas["LibraryListItemResponse"] => ({
    ...library,
    role: "Owner",
    joinedAt: library.createdAt,
    activeBookCount: data
      .booksOf(library.id)
      .filter((book) => book.state === "Active").length,
  });

  const list = () =>
    json({
      items: data
        .all("library")
        .sort(
          (a, b) => compare(b.createdAt, a.createdAt) || compare(b.id, a.id),
        )
        .map(item),
      nextCursor: null,
    } satisfies Schemas["LibraryListResponse"]);

  const one = ({ path }: Call) => {
    const library = data.get("library", path.library);
    return library === undefined ? libraryMissing() : json(item(library));
  };

  const create = async (call: Call) => {
    const body = await bodyOf<Schemas["CreateLibraryRequest"]>(call);
    const content = {
      name: requiredLine(body.name, 120),
      description: optionalText(body.description, 2000),
      isVisibleOnProfile: body.isVisibleOnProfile,
    };
    const answer = (library: StoredLibrary, status: number) =>
      json(
        { ...library, role: "Owner" } satisfies Schemas["LibraryResponse"],
        status,
      );
    const replay = data.replay(call, content);
    if (!replay.same) return problem(409, "libraries.idempotency_conflict");
    const known = data.get("library", replay.result);
    if (known !== undefined) return answer(known, 200);
    const library = { id: data.newId(), ...content, createdAt: data.time() };
    await data.save([data.put("library", library), replay.done(library.id)]);
    return answer(library, 201);
  };

  return [
    { method: "GET", path: "/libraries", answer: list },
    {
      method: "POST",
      path: "/libraries",
      invalid: "libraries.invalid_request",
      answer: create,
    },
    { method: "GET", path: "/libraries/:library", answer: one },
  ];
}
