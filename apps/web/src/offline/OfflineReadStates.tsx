import { useTranslation } from "react-i18next";

export function OfflineSavedNotice({ fetchedAt }: { fetchedAt: string }) {
  const { t, i18n } = useTranslation();
  return (
    <div
      role="status"
      className="mb-5 rounded-2xl border border-accent bg-accent-soft/40 px-5 py-4 text-sm text-ink"
    >
      <p className="font-semibold">{t("offline.savedTitle")}</p>
      <p className="mt-1 text-muted">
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
    <div role="alert" className="rounded-2xl border border-line bg-paper p-8">
      <h2 className="font-display text-2xl font-semibold text-ink">{title}</h2>
      <p className="mt-3 leading-7 text-muted">{description}</p>
      <button
        type="button"
        onClick={onRetry}
        className="mt-6 min-h-11 rounded-full bg-brand px-6 text-sm font-semibold text-brand-contrast focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-brand"
      >
        {t("offline.retry")}
      </button>
    </div>
  );
}
