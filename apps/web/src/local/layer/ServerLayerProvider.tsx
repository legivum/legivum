import {
  useEffect,
  useLayoutEffect,
  useMemo,
  useState,
  type ReactNode,
} from "react";

import { useLocalDataStore, type LocalDataScope } from "../../offline";
import type { ServerDoor } from "./serverDoor";
import type { ServerLayer, WaitingChange } from "./serverLayer";
import { ServerLayerContext } from "./serverLayerContext";

/**
 * Opens the layer with the saved data of an account and closes it with it, so
 * that the rules about who may see that data hold here too.
 */
export function ServerLayerProvider({
  scope,
  door,
  isVerified,
  children,
}: {
  readonly scope: LocalDataScope | null;
  /** `null` without a server: then there is nothing to send. */
  readonly door: ServerDoor | null;
  /** The server has confirmed the session. */
  readonly isVerified: boolean;
  readonly children: ReactNode;
}) {
  const { status, store } = useLocalDataStore();
  const [layer, setLayer] = useState<ServerLayer | null>(null);
  const [waiting, setWaiting] = useState<readonly WaitingChange[]>([]);
  const [decisions, setDecisions] = useState(0);

  // Before the screens ask for the first time.
  useLayoutEffect(() => {
    if (door === null) return;
    if (scope !== null && status === "opening") door.expectSoon();
    else if (status !== "ready") door.place(null);
  }, [door, scope, status]);

  useEffect(() => {
    if (door === null || scope === null || store === null) return;
    door.expectSoon();

    let end: (() => void) | null = null;
    let isOver = false;
    void import("./openServerLayer")
      .then(({ openServerLayer }) => openServerLayer(scope, store))
      .then(
        (opened) => {
          if (isOver) {
            opened.close();
            return;
          }
          end = () => {
            door.leave(opened.layer);
            opened.close();
          };
          const show = () => {
            setWaiting(opened.layer.waiting);
            setDecisions(opened.layer.decisions);
          };
          opened.layer.subscribe(show);
          show();
          setLayer(opened.layer);
          // Whoever asks from now on goes through it: it has to know the way.
          opened.layer.connect(door.remote, false);
          door.place(opened.layer);
        },
        () => {
          // Without room for it, everything goes to the server as before.
          if (!isOver) door.place(null);
        },
      );
    return () => {
      isOver = true;
      end?.();
      setLayer(null);
      setWaiting([]);
    };
  }, [door, scope, store]);

  useEffect(() => {
    if (layer === null || door === null) return;
    layer.connect(door.remote, isVerified);
    if (!isVerified) return;
    const hurry = () => {
      if (document.visibilityState === "visible") layer.hurry();
    };
    window.addEventListener("online", hurry);
    window.addEventListener("focus", hurry);
    document.addEventListener("visibilitychange", hurry);
    return () => {
      window.removeEventListener("online", hurry);
      window.removeEventListener("focus", hurry);
      document.removeEventListener("visibilitychange", hurry);
    };
  }, [door, isVerified, layer]);

  const value = useMemo(
    () => ({ layer, waiting, decisions }),
    [decisions, layer, waiting],
  );
  return <ServerLayerContext value={value}>{children}</ServerLayerContext>;
}
