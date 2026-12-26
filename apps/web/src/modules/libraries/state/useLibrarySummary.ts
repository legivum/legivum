import { useEffect, useState } from "react";

import { useLocalDataStore } from "../../../offline";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { getLibrary, type LibraryListItem } from "../api/libraryApi";

export type LibrarySummary = Readonly<{
  name: string | null;
  role: string | null;
}>;

// Resolves a library's name and the caller's role for screens reached by a
// direct link or a reload, when no navigation state carries them: one read of
// that library, falling back to the offline copy of the first library page.
// When navigation already supplied the name, nothing is fetched.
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
      const cancelled = () => !active;
      const outcome = await getLibrary(client, libraryId);
      if (cancelled()) return;
      if (outcome.kind === "ok") {
        setFound({
          libraryId,
          name: outcome.library.name,
          role: outcome.library.role,
        });
        return;
      }
      if (outcome.kind !== "unavailable") return;
      try {
        const cached = await store?.readLibraryPage(null);
        const match = cached === null ? undefined : pick(cached?.items ?? []);
        if (!cancelled() && match !== undefined) {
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

// Only members who may edit books can change what a book says. Unknown roles
// keep the entry, as above.
export function mayEditBooks(role: string | null): boolean {
  return role !== "Viewer";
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
