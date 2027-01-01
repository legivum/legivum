import { bodyOf, json, problem, type Call, type Route } from "./http";
import type {
  LocalData,
  Schemas,
  StoredCover,
  StoredPicture,
} from "./localData";
import { encodePicture } from "./picture";
import { InvalidRequest, optionalNumber } from "./rules";

const missing = () => problem(404, "media.cover_not_found");
const changedMeanwhile = () => problem(409, "media.cover_revision_conflict");

export function coverRoutes(data: LocalData): readonly Route[] {
  const look = (call: Call) => {
    const book = data.bookOfEntry(call);
    if (book === undefined) return missing();
    const cover = data.coverOf(book);
    return json({
      revision: cover?.revision ?? 0,
      present: (cover?.front ?? null) !== null,
      canEdit: true,
      width: cover?.front?.width ?? null,
      height: cover?.front?.height ?? null,
      design: cover?.design ?? null,
      spinePresent: (cover?.spine ?? null) !== null,
    } satisfies Schemas["BookCoverResponse"]);
  };

  const change = async (
    call: Call,
    what: string,
    next: () =>
      | Partial<StoredCover>
      | Response
      | Promise<Partial<StoredCover> | Response>,
  ) => {
    const expected = optionalNumber(
      call.query.get("expectedRevision") ?? undefined,
      0,
      Number.MAX_SAFE_INTEGER,
    );
    if (expected === null) throw new InvalidRequest();
    const book = data.bookOfEntry(call);
    if (book === undefined) return missing();
    const id = book.edition.catalogEntryId;
    const replay = data.replay(call, [id, what, expected]);
    if (!replay.same) return changedMeanwhile();
    if (replay.result !== undefined) return json(JSON.parse(replay.result));
    const before: StoredCover = data.coverOf(book) ?? {
      id,
      revision: 0,
      design: null,
      front: null,
      spine: null,
    };
    if (before.revision !== expected) return changedMeanwhile();
    const changes = await next();
    if (changes instanceof Response) return changes;
    const cover = { ...before, ...changes, revision: before.revision + 1 };
    const result = {
      revision: cover.revision,
      present: cover.front !== null,
      design: cover.design,
      spinePresent: cover.spine !== null,
    } satisfies Schemas["BookCoverMutationResponse"];
    await data.save([
      data.put("cover", cover),
      replay.done(JSON.stringify(result)),
    ]);
    for (const side of ["front", "spine"] as const) {
      const old = before[side];
      if (old !== null && old !== cover[side])
        await data.store.deletePicture(old.name).catch(() => undefined);
    }
    return json(result);
  };

  const keepPicture = async (call: Call): Promise<StoredPicture | Response> => {
    const encoded = await encodePicture(await call.request.blob());
    if (encoded === null) return problem(422, "media.cover_invalid_image");
    const { blob, width, height } = encoded;
    const name = data.newId();
    // Before the record that names it, so a name never leads nowhere.
    await data.store.writePicture(name, blob);
    return { name, width, height };
  };

  const picture = async (call: Call, side: "front" | "spine") => {
    const book = data.bookOfEntry(call);
    const name =
      book === undefined ? undefined : data.coverOf(book)?.[side]?.name;
    const blob = name === undefined ? null : await data.store.readPicture(name);
    return blob === null
      ? missing()
      : new Response(blob, { headers: { "Content-Type": "image/jpeg" } });
  };

  const design = async (call: Call) => {
    const body = await bodyOf<Schemas["SetBookCoverDesignRequest"]>(call);
    const chosen = body.design ?? null;
    if (
      chosen !== null &&
      !/^(classic|band|rules|minimal):([0-9]|1[0-5])$/u.test(chosen)
    )
      throw new InvalidRequest("media.cover_design_invalid");
    return change(call, `design ${chosen ?? ""}`, () => ({ design: chosen }));
  };

  const cover = "/libraries/:library/catalog-entries/:entry/cover";
  const invalid = "media.cover_request_invalid";
  return [
    { method: "GET", path: cover, answer: look },
    { method: "PUT", path: `${cover}/design`, invalid, answer: design },
    ...(["front", "spine"] as const).flatMap((side): Route[] => {
      const path = side === "spine" ? `${cover}/spine` : cover;
      return [
        {
          method: "PUT",
          path,
          invalid,
          answer: (call) =>
            change(call, `PUT ${side}`, async () => {
              const kept = await keepPicture(call);
              return kept instanceof Response ? kept : { [side]: kept };
            }),
        },
        {
          method: "DELETE",
          path,
          invalid,
          answer: (call) =>
            change(call, `DELETE ${side}`, () => ({ [side]: null })),
        },
        {
          method: "GET",
          path: `${path}/content`,
          answer: (call) => picture(call, side),
        },
      ];
    }),
  ];
}
