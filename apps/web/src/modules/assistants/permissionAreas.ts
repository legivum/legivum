import type { components } from "../../shared/api/generated/schema";

/** One line of the permission page, as the server describes it. */
export type PermissionArea = components["schemas"]["PermissionArea"];
export type Permissions = ReadonlySet<string>;
export type AreaChoice = "off" | "see" | "change";

const areaNames = [
  "books",
  "categories",
  "places",
  "readings",
  "timer",
  "to-read",
  "goal",
  "notes",
] as const;
export type AreaName = (typeof areaNames)[number];
type NamedArea = PermissionArea & Readonly<{ name: AreaName }>;

/** A newer server may offer areas this app has no words for; they stay off. */
export function namedAreas(
  areas: readonly PermissionArea[],
): readonly NamedArea[] {
  return areas.filter((area): area is NamedArea =>
    (areaNames as readonly string[]).includes(area.name),
  );
}

export function choiceOf(
  permissions: Permissions,
  area: PermissionArea,
): AreaChoice {
  if (area.change.some((name) => permissions.has(name))) return "change";
  return area.see.some((name) => permissions.has(name)) ? "see" : "off";
}

/** An area that opens nothing alone takes the other along, and leaves with it. */
export function choose(
  permissions: Permissions,
  areas: readonly PermissionArea[],
  area: PermissionArea,
  choice: AreaChoice,
): Permissions {
  const next = new Set(permissions);
  for (const name of [...area.see, ...area.change]) next.delete(name);
  if (choice !== "off") {
    for (const name of area.see) next.add(name);
    if (choice === "change") for (const name of area.change) next.add(name);
    const needed = areas.find((other) => other.name === area.needs);
    if (needed !== undefined && choiceOf(next, needed) === "off") {
      return choose(next, areas, needed, "see");
    }
    return next;
  }
  return areas
    .filter((other) => other.needs === area.name)
    .reduce<Permissions>(
      (current, other) => choose(current, areas, other, "off"),
      next,
    );
}

const presetNames = ["read", "helper", "bookmark", "everything"] as const;
export type PresetName = (typeof presetNames)[number];
export type Preset = Readonly<{ name: PresetName; permissions: Permissions }>;

// A device in a book: the two lists it chooses from, and the timer.
const bookmark = ["reading:read", "sessions:write", "lists:read"];

function preset(
  name: PresetName,
  areas: readonly PermissionArea[],
): Permissions {
  if (name === "bookmark") {
    const offered = areas.flatMap((area) => [...area.see, ...area.change]);
    // Without the timer, on an older server, it would be no bookmark.
    return new Set(
      bookmark.every((permission) => offered.includes(permission))
        ? bookmark
        : [],
    );
  }
  return new Set(
    areas
      .filter((area) => name === "everything" || !area.isSensitive)
      .flatMap((area) =>
        name === "read" ? area.see : [...area.see, ...area.change],
      ),
  );
}

/** What is chosen at first: nothing private, and nothing that changes data. */
export function readOnly(areas: readonly PermissionArea[]): Permissions {
  return preset("read", namedAreas(areas));
}

/** A bookmark, also one that may write down the page. */
export function isBookmark(permissions: Permissions): boolean {
  return (
    bookmark.every((name) => permissions.has(name)) &&
    [...permissions].every(
      (name) => bookmark.includes(name) || name === "reading:write",
    )
  );
}

/** The ready-made choices that differ here; none when there is nothing to choose. */
export function presetsOf(
  areas: readonly PermissionArea[],
  forDevices: boolean,
): readonly Preset[] {
  const different: Preset[] = [];
  for (const name of presetNames) {
    if (name === "bookmark" && !forDevices) continue;
    const permissions = preset(name, areas);
    if (
      permissions.size > 0 &&
      !different.some((other) => sameChoice(other.permissions, permissions))
    ) {
      different.push({ name, permissions });
    }
  }
  return different.length > 1 ? different : [];
}

export function sameChoice(left: Permissions, right: Permissions): boolean {
  return left.size === right.size && [...left].every((name) => right.has(name));
}

/** A place, or a note on a copy, is always part of something else. */
export function opensSomething(permissions: Permissions): boolean {
  return [...permissions].some(
    (name) => name !== "locations:read" && name !== "notes:read",
  );
}

/** In the server's order, whatever order they were chosen in. */
export function chosen(
  permissions: Permissions,
  areas: readonly PermissionArea[],
): string[] {
  return areas
    .flatMap((area) => [...area.see, ...area.change])
    .filter((name) => permissions.has(name));
}

export function changesSomething(
  permissions: Permissions,
  areas: readonly PermissionArea[],
): boolean {
  return areas.some((area) => choiceOf(permissions, area) === "change");
}
