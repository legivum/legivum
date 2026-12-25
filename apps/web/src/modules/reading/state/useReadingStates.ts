import { useEffect, useMemo, useRef, useState } from "react";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { getReadingStates, type ReadingState } from "../api/readingApi";

/** The most works the server answers for at once. */
const MOST_AT_ONCE = 50;

interface Known {
  readonly client: LegivumApiClient;
  readonly version: number;
  /** Every work asked about with success; null when it was never read. */
  readonly states: ReadonlyMap<string, ReadingState | null>;
  readonly failed: ReadonlySet<string>;
}

export function useReadingStates(
  client: LegivumApiClient,
  workIds: readonly string[],
  // Increment to fetch again after a reading changed elsewhere on the page.
  version = 0,
): Readonly<{
  loaded: boolean;
  available: boolean;
  /** Whether the server has answered for this work. */
  isKnown: (workId: string) => boolean;
  byWorkId: ReadonlyMap<string, ReadingState>;
}> {
  const key = [...new Set(workIds)].sort().join(",");
  const [known, setKnown] = useState<Known | null>(null);
  // What the next effect builds on, without running again for every answer.
  const latest = useRef<Known | null>(null);

  useEffect(() => {
    let active = true;
    const ids = key === "" ? [] : key.split(",");
    const before = latest.current;
    const current =
      before?.client === client && before.version === version ? before : null;
    // A longer list only asks about the works that are new on it.
    const missing = ids.filter((id) => current?.states.has(id) !== true);
    const add = (
      asked: readonly string[],
      items: readonly ReadingState[] | null,
    ) => {
      const base = latest.current?.client === client ? latest.current : null;
      const states = new Map(base?.states);
      const failed = new Set(base?.failed);
      for (const id of asked) {
        if (items === null) failed.add(id);
        else {
          failed.delete(id);
          states.set(id, null);
        }
      }
      for (const item of items ?? []) states.set(item.workId, item);
      latest.current = { client, version, states, failed };
      setKnown(latest.current);
    };
    for (let from = 0; from < missing.length; from += MOST_AT_ONCE) {
      const asked = missing.slice(from, from + MOST_AT_ONCE);
      void getReadingStates(client, asked).then((outcome) => {
        if (active) add(asked, outcome.kind === "ok" ? outcome.items : null);
      });
    }
    return () => {
      active = false;
    };
  }, [client, key, version]);

  return useMemo(() => {
    const mine = known?.client === client ? known : null;
    const ids = key === "" ? [] : key.split(",");
    const isKnown = (id: string) => mine?.states.has(id) === true;
    return {
      loaded: ids.every((id) => isKnown(id) || mine?.failed.has(id) === true),
      available: ids.every(isKnown),
      isKnown,
      byWorkId: new Map(
        [...(mine?.states ?? [])].flatMap(([id, state]) =>
          state === null ? [] : [[id, state] as const],
        ),
      ),
    };
  }, [client, key, known]);
}
