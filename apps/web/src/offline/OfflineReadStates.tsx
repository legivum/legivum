import { useTranslation } from "react-i18next";

export function OfflineSavedNotice({ fetchedAt }: { fetchedAt: string }) {
  const { t, i18n } = useTranslation();
  return (
    <div role="status" className="notice notice--warn mb-5">
      <p>{t("offline.savedTitle")}</p>
      <p>
        {t("offline.savedDescription", {
          date: new Intl.DateTimeFormat(i18n.language, {
            dateStyle: "medium",
            timeStyle: "short",
          }).format(new Date(fetchedAt)),
        })}
      </p>
    </div>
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
  return (
    <div role="alert" className="empty">
      <h2>{title}</h2>
      <p>{description}</p>
      <button type="button" onClick={onRetry} className="btn btn--primary mt-3">
        {t("offline.retry")}
      </button>
    </div>
  );
}
