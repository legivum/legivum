import { useEffect, useState } from "react";

import { useLocalDataStore } from "../../../offline";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { listLibraries, type LibraryListItem } from "../api/libraryApi";

export type LibrarySummary = Readonly<{
  name: string | null;
  role: string | null;
}>;

const pageLimit = 10;

// Resolves a library's name and the caller's role for screens reached by a
// direct link or a reload, when no navigation state carries them. The API has
// no single-library read, so this walks the caller's library list (bounded)
// and falls back to the offline copy of its first page. When navigation
// already supplied the name, nothing is fetched.
export function useLibrarySummary(
  client: LegivumApiClient,
  libraryId: string,
  knownName?: string,
  knownRole?: string,
): LibrarySummary {
  const { store } = useLocalDataStore();
  const [found, setFound] = useState<
    (LibrarySummary & { libraryId: string }) | null
  >(null);

  useEffect(() => {
    if (knownName !== undefined) return;
    let active = true;
    const pick = (items: readonly LibraryListItem[]) =>
      items.find((library) => library.id === libraryId);
    const resolve = async () => {
      let cursor: string | undefined;
      for (let page = 0; page < pageLimit; page++) {
        const outcome = await listLibraries(client, cursor);
        if (!active) return;
        if (outcome.kind !== "ok") break;
        const match = pick(outcome.items);
        if (match !== undefined) {
          setFound({ libraryId, name: match.name, role: match.role });
          return;
        }
        if (outcome.nextCursor === null) return;
        cursor = outcome.nextCursor;
      }
      try {
        const cached = await store?.readLibraryPage(null);
        const match = cached === null ? undefined : pick(cached?.items ?? []);
        if (active && match !== undefined) {
          setFound({ libraryId, name: match.name, role: match.role });
        }
      } catch {
        // Without a cached page the generic title remains.
      }
    };
    void resolve();
    return () => {
      active = false;
    };
  }, [client, knownName, libraryId, store]);

  const current = found?.libraryId === libraryId ? found : null;
  return {
    name: current?.name ?? knownName ?? null,
    role: current?.role ?? knownRole ?? null,
  };
}

export function canManageMembers(role: string | null): boolean {
  return role === "Owner" || role === "Admin";
}

// Unknown roles keep the entry visible: the members page explains when the
// caller lacks access.
export function mayManageMembers(role: string | null): boolean {
  return role === null || canManageMembers(role);
}

export function readLibraryState(state: unknown): {
  libraryName?: string;
  libraryRole?: string;
} {
  if (typeof state !== "object" || state === null) return {};
  const name =
    "libraryName" in state && typeof state.libraryName === "string"
      ? state.libraryName
      : undefined;
  const role =
    "libraryRole" in state && typeof state.libraryRole === "string"
      ? state.libraryRole
      : undefined;
  return {
    ...(name === undefined ? {} : { libraryName: name }),
    ...(role === undefined ? {} : { libraryRole: role }),
  };
}
