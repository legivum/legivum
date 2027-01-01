import { createContext, useContext, useEffect, useRef } from "react";

/** Whether the server is out of reach; never without a server. */
export const ConnectionContext = createContext(false);

export const useIsOffline = (): boolean => useContext(ConnectionContext);

/** Shorter than this, one request failed while the others were answered. */
const ABSENCE = 1_500;

/**
 * Loads again when the connection is back, for a part that could not load
 * without one. A part that fails although the server answers keeps its button,
 * so that it does not ask for ever.
 */
export function useWhenBack(load: (() => void) | null): void {
  const isOffline = useIsOffline();
  const latest = useRef(load);
  const returned = useRef(false);
  useEffect(() => {
    latest.current = load;
  });
  useEffect(() => {
    if (!isOffline) return;
    const since = Date.now();
    return () => {
      if (Date.now() - since >= ABSENCE) returned.current = true;
    };
  }, [isOffline]);
  useEffect(() => {
    if (isOffline || !returned.current) return;
    returned.current = false;
    latest.current?.();
  }, [isOffline]);
}
