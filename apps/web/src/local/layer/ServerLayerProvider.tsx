import {
  useEffect,
  useLayoutEffect,
  useMemo,
  useRef,
  useState,
  useSyncExternalStore,
  type ReactNode,
} from "react";

import {
  ConnectionContext,
  useLocalDataStore,
  type LocalDataScope,
} from "../../offline";
import type { ServerDoor } from "./serverDoor";
import type { ServerLayer, WaitingChange } from "./serverLayer";
import { ServerLayerContext } from "./serverLayerContext";

/** How often the server is looked for while it does not answer. */
const LOOK_EVERY = 20_000;

const always = () => () => undefined;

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
  const [inStepAt, setInStepAt] = useState<string | null>(null);
  const isAnswering = useSyncExternalStore(
    door?.subscribe ?? always,
    () => door?.isAnswering ?? true,
  );
  const origin = scope?.instanceOrigin;
  const isOffline =
    door !== null && scope !== null && !(isVerified && isAnswering);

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
            setInStepAt(opened.layer.inStepAt);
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

  // An unconfirmed session is asked about by the sign-in itself.
  useEffect(() => {
    if (door === null || origin === undefined || !isVerified) return;
    const lost = () => {
      door.heard(false);
    };
    const look = () => {
      if (!door.isAnswering && document.visibilityState === "visible")
        void door.look(origin);
    };
    const timer = isAnswering ? undefined : setInterval(look, LOOK_EVERY);
    window.addEventListener("offline", lost);
    window.addEventListener("online", look);
    window.addEventListener("focus", look);
    document.addEventListener("visibilitychange", look);
    return () => {
      clearInterval(timer);
      window.removeEventListener("offline", lost);
      window.removeEventListener("online", look);
      window.removeEventListener("focus", look);
      document.removeEventListener("visibilitychange", look);
    };
  }, [door, isAnswering, isVerified, origin]);

  // What waits does not sit out its delay once the server is there again.
  const wasAway = useRef(false);
  useEffect(() => {
    if (isAnswering && wasAway.current && isVerified) layer?.hurry();
    wasAway.current = !isAnswering;
  }, [isAnswering, isVerified, layer]);

  const value = useMemo(
    () => ({ layer, waiting, decisions, inStepAt }),
    [decisions, inStepAt, layer, waiting],
  );
  return (
    <ConnectionContext value={isOffline}>
      <ServerLayerContext value={value}>{children}</ServerLayerContext>
    </ConnectionContext>
  );
}
