import { useEffect, useMemo, useState } from "react";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { getReadingStates, type ReadingState } from "../api/readingApi";

export function useReadingStates(
  client: LegivumApiClient,
  workIds: readonly string[],
  // Increment to fetch again after a reading changed elsewhere on the page.
  version = 0,
): Readonly<{
  loaded: boolean;
  available: boolean;
  byWorkId: ReadonlyMap<string, ReadingState>;
}> {
  const key = [...new Set(workIds)].sort().join(",");
  const [result, setResult] = useState<Readonly<{
    key: string;
    available: boolean;
    byWorkId: ReadonlyMap<string, ReadingState>;
  }> | null>(null);

  useEffect(() => {
    let active = true;
    const ids = key === "" ? [] : key.split(",");
    void getReadingStates(client, ids).then((outcome) => {
      if (!active) return;
      setResult({
        key,
        available: outcome.kind === "ok",
        byWorkId:
          outcome.kind === "ok"
            ? new Map(outcome.items.map((item) => [item.workId, item]))
            : new Map(),
      });
    });
    return () => {
      active = false;
    };
  }, [client, key, version]);

  return useMemo(
    () => ({
      loaded: result?.key === key,
      available: result?.key === key && result.available,
      byWorkId: result?.key === key ? result.byWorkId : new Map(),
    }),
    [key, result],
  );
}
