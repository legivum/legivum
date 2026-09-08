import { useCallback, useEffect, useState } from "react";

import { listLibraryLocations, type LibraryLocation } from "../../libraries";
import type { LegivumApiClient } from "../../../shared/api/apiClient";

export type LibraryLocationsStatus =
  "loading" | "ready" | "unauthorized" | "unavailable" | "error";

export interface LibraryLocationsState {
  readonly status: LibraryLocationsStatus;
  readonly locations: readonly LibraryLocation[];
  readonly isTruncated: boolean;
  /** Add a newly created location to the in-memory list. */
  readonly append: (location: LibraryLocation) => void;
}

interface LoadedState {
  readonly libraryId: string;
  readonly status: LibraryLocationsStatus;
  readonly locations: readonly LibraryLocation[];
  readonly isTruncated: boolean;
}

/**
 * Loads the bounded location list for a library exactly once per library. Draft
 * cards reuse the same list instead of issuing a request per draft. State is
 * only written from the async callback; until it resolves for the current
 * library the derived status stays `loading`.
 */
export function useLibraryLocations(
  client: LegivumApiClient,
  libraryId: string,
): LibraryLocationsState {
  const [loaded, setLoaded] = useState<LoadedState | null>(null);

  useEffect(() => {
    let active = true;
    void listLibraryLocations(client, libraryId).then((outcome) => {
      if (!active) return;
      setLoaded({
        libraryId,
        status: outcome.kind === "ok" ? "ready" : mapFailure(outcome.kind),
        locations: outcome.kind === "ok" ? outcome.items : [],
        isTruncated: outcome.kind === "ok" ? outcome.isTruncated : false,
      });
    });
    return () => {
      active = false;
    };
  }, [client, libraryId]);

  const append = useCallback(
    (location: LibraryLocation) => {
      setLoaded((current) =>
        current !== null && current.libraryId === libraryId
          ? { ...current, locations: [...current.locations, location] }
          : current,
      );
    },
    [libraryId],
  );

  const current =
    loaded !== null && loaded.libraryId === libraryId
      ? loaded
      : { status: "loading" as const, locations: [], isTruncated: false };

  return {
    status: current.status,
    locations: current.locations,
    isTruncated: current.isTruncated,
    append,
  };
}

function mapFailure(
  kind: "unauthorized" | "not-found" | "unavailable" | "error",
): LibraryLocationsStatus {
  if (kind === "unauthorized") return "unauthorized";
  if (kind === "error") return "error";
  return "unavailable";
}
