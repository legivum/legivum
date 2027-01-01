import { bodyOf, compare, json, problem, type Call, type Route } from "./http";
import { libraryMissing } from "./libraries";
import type { LocalData, Schemas, StoredLocation } from "./localData";
import {
  InvalidRequest,
  optionalNumber,
  optionalText,
  requiredId,
  requiredLine,
} from "./rules";

const MAXIMUM_DEPTH = 16;
const MAXIMUM_COUNT = 500;

export const placeMissing = () => problem(404, "libraries.location_not_found");

export function placeRoutes(data: LocalData): readonly Route[] {
  const answer = (place: StoredLocation): Schemas["LocationResponse"] => ({
    id: place.id,
    libraryId: place.libraryId,
    parentLocationId: place.parentLocationId,
    name: place.name,
    type: place.type,
    description: place.description,
    depth: place.depth,
    sortOrder: place.sortOrder,
  });

  const list = ({ path }: Call) => {
    if (data.get("library", path.library) === undefined)
      return libraryMissing();
    const places = data
      .all("location")
      .filter((place) => place.libraryId === path.library)
      .sort(
        (a, b) =>
          a.depth - b.depth ||
          // A place inside nothing has depth 0, so both have one or neither.
          compare(a.parentLocationId ?? "", b.parentLocationId ?? "") ||
          a.sortOrder - b.sortOrder ||
          compare(a.name, b.name) ||
          compare(a.id, b.id),
      );
    return json({
      items: places.slice(0, MAXIMUM_COUNT).map(answer),
      isTruncated: places.length > MAXIMUM_COUNT,
    } satisfies Schemas["LocationListResponse"]);
  };

  const create = async (call: Call) => {
    const body = await bodyOf<Schemas["CreateLocationRequest"]>(call);
    const libraryId = call.path.library ?? "";
    if (data.get("library", libraryId) === undefined) return libraryMissing();
    const parentLocationId =
      body.parentLocationId === null || body.parentLocationId === undefined
        ? null
        : requiredId(body.parentLocationId);
    const parent = data.get("location", parentLocationId);
    if (parentLocationId !== null && parent?.libraryId !== libraryId)
      return problem(404, "libraries.location_parent_not_found");
    const depth = parent === undefined ? 0 : parent.depth + 1;
    if (depth > MAXIMUM_DEPTH) throw new InvalidRequest();
    const content = {
      libraryId,
      parentLocationId,
      name: requiredLine(body.name, 120),
      type:
        body.type === null || body.type === undefined
          ? null
          : requiredLine(body.type, 40),
      description: optionalText(body.description, 2000),
      depth,
      sortOrder: optionalNumber(body.sortOrder, 0, 2_147_483_647) ?? 0,
    };
    const replay = data.replay(call, content);
    if (!replay.same) return problem(409, "libraries.idempotency_conflict");
    const known = data.get("location", replay.result);
    if (known !== undefined) return json(answer(known));
    const place = { id: data.newId(), ...content, createdAt: data.time() };
    await data.save([data.put("location", place), replay.done(place.id)]);
    return json(answer(place), 201);
  };

  const path = "/libraries/:library/locations";
  return [
    { method: "GET", path, answer: list },
    {
      method: "POST",
      path,
      invalid: "libraries.location_invalid",
      answer: create,
    },
  ];
}
