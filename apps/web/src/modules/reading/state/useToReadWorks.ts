import { useEffect, useMemo, useState } from "react";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { getToReadWorks, type ToReadWork } from "../api/toReadApi";
import { onToReadChange } from "./toReadChanges";

export type ToReadIndex = Readonly<{
  /** False until the server has answered. */
  known: boolean;
  byWorkId: ReadonlyMap<string, ToReadWork>;
}>;

/** Which works are on the reader's list, for a page that shows many books. */
export function useToReadWorks(
  client: LegivumApiClient,
  enabled = true,
): ToReadIndex {
  const [answer, setAnswer] = useState<{
    readonly client: LegivumApiClient;
    readonly works: readonly ToReadWork[];
  } | null>(null);

  useEffect(() => {
    if (!enabled) return;
    let latest = 0;
    let active = true;
    const load = () => {
      const version = ++latest;
      void getToReadWorks(client).then((outcome) => {
        if (!active || version !== latest || outcome === null) return;
        setAnswer({ client, works: outcome.works });
      });
    };
    load();
    const unsubscribe = onToReadChange(load);
    return () => {
      active = false;
      unsubscribe();
    };
  }, [client, enabled]);

  return useMemo(() => {
    const works =
      enabled && answer?.client === client ? answer.works : undefined;
    return {
      known: works !== undefined,
      byWorkId: new Map((works ?? []).map((work) => [work.workId, work])),
    };
  }, [answer, client, enabled]);
}
