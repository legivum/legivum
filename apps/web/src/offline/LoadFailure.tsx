import type { ReactNode } from "react";
import { useTranslation } from "react-i18next";

import { useIsOffline, useWhenBack } from "./connection";

/**
 * In place of a page that did not load. Without a connection it says that the
 * page needs one and loads by itself when it is back; trying again is offered
 * only when the server could be asked.
 */
export function LoadFailure({
  title,
  description,
  onRetry,
  heading: Heading = "h2",
  children,
}: Readonly<{
  title: string;
  description?: string | undefined;
  onRetry: () => void;
  heading?: "h1" | "h2" | undefined;
  /** What can be done instead. */
  children?: ReactNode;
}>) {
  const { t } = useTranslation();
  const isOffline = useIsOffline();
  useWhenBack(onRetry);
  const text = isOffline ? t("offline.pageText") : description;
  return (
    <div role="alert" className={isOffline ? "empty" : "error-state"}>
      <Heading className={Heading === "h1" ? "t-h2" : undefined}>
        {isOffline ? t("offline.pageTitle") : title}
      </Heading>
      {text === undefined ? null : <p>{text}</p>}
      {isOffline ? null : (
        <button
          type="button"
          onClick={onRetry}
          className="btn btn--primary mt-3"
        >
          {t("offline.retry")}
        </button>
      )}
      {children}
    </div>
  );
}

/** The same for a part of a page that works otherwise. */
export function PartFailure({
  text,
  onRetry,
}: Readonly<{ text: string; onRetry?: (() => void) | undefined }>) {
  const { t } = useTranslation();
  const isOffline = useIsOffline();
  useWhenBack(onRetry ?? null);
  return (
    <div className="flex flex-wrap items-center gap-x-3 gap-y-2">
      <p role="alert" className="status-text m-0">
        {isOffline ? t("offline.part") : text}
      </p>
      {isOffline || onRetry === undefined ? null : (
        <button
          type="button"
          className="btn btn--secondary btn--sm"
          onClick={onRetry}
        >
          {t("offline.retry")}
        </button>
      )}
    </div>
  );
}
