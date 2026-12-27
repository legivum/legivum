import { useEffect } from "react";

const FIRST_RECHECK_DELAY_MS = 5_000;
const MAX_RECHECK_DELAY_MS = 60_000;
export const LEASE_CHECK_INTERVAL_MS = 60_000;

/**
 * While a session is open from saved data only: asks the server again, first
 * soon and then less often, and closes the data when its lease ends. Nothing
 * runs without an account.
 */
export function useOfflineRecheck({
  offlineAccountId,
  canOpenOffline,
  revalidate,
  onLeaseEnded,
  recheckIntervalMs = LEASE_CHECK_INTERVAL_MS,
}: Readonly<{
  offlineAccountId: string | null;
  canOpenOffline: (accountId: string) => Promise<boolean>;
  revalidate: () => Promise<unknown>;
  onLeaseEnded: () => void;
  recheckIntervalMs?: number;
}>): void {
  useEffect(() => {
    if (offlineAccountId === null) return;
    let active = true;
    let delay = FIRST_RECHECK_DELAY_MS;
    let retryTimer: number | undefined;
    const checkServer = () => {
      window.clearTimeout(retryTimer);
      void revalidate().finally(() => {
        if (!active) return;
        // Several wake-ups can share one check; keep a single timer.
        window.clearTimeout(retryTimer);
        retryTimer = window.setTimeout(checkServer, delay);
        delay = Math.min(delay * 2, MAX_RECHECK_DELAY_MS);
      });
    };
    const checkLease = async () => {
      const allowed = await canOpenOffline(offlineAccountId);
      if (active && !allowed) onLeaseEnded();
    };
    const wake = () => {
      if (document.visibilityState === "hidden") return;
      void checkLease();
      checkServer();
    };
    retryTimer = window.setTimeout(checkServer, delay);
    const leaseTimer = window.setInterval(() => {
      void checkLease();
    }, recheckIntervalMs);
    window.addEventListener("online", wake);
    window.addEventListener("focus", wake);
    document.addEventListener("visibilitychange", wake);
    return () => {
      active = false;
      window.clearTimeout(retryTimer);
      window.clearInterval(leaseTimer);
      window.removeEventListener("online", wake);
      window.removeEventListener("focus", wake);
      document.removeEventListener("visibilitychange", wake);
    };
  }, [
    canOpenOffline,
    offlineAccountId,
    onLeaseEnded,
    recheckIntervalMs,
    revalidate,
  ]);
}
