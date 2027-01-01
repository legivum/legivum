import { useTranslation } from "react-i18next";

import { useIsOffline, useWhenBack } from "./connection";

/** The sign in the header says that there is no connection. */
export function OfflineSavedNotice({ fetchedAt }: { fetchedAt: string }) {
  const { t, i18n } = useTranslation();
  const date = new Intl.DateTimeFormat(i18n.language, {
    dateStyle: "medium",
    timeStyle: "short",
  }).format(new Date(fetchedAt));
  return (
    <p role="status" className="t-caption t-muted mb-3">
      {t("offline.savedAt", { date })}
    </p>
  );
}

export function OfflineEmptyState({
  description,
  onRetry,
  title,
}: {
  readonly description: string;
  readonly onRetry: () => void;
  readonly title: string;
}) {
  const { t } = useTranslation();
  const isOffline = useIsOffline();
  useWhenBack(onRetry);
  return (
    <div role="alert" className="empty">
      <h2>{title}</h2>
      <p>{description}</p>
      {isOffline ? null : (
        <button
          type="button"
          onClick={onRetry}
          className="btn btn--primary mt-3"
        >
          {t("offline.retry")}
        </button>
      )}
    </div>
  );
}
