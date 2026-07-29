import { useTranslation } from "react-i18next";

export function RoutePending() {
  const { t } = useTranslation();

  return (
    <section
      className="grid min-h-[calc(100dvh-5rem)] place-items-center px-5"
      role="status"
    >
      <div className="flex items-center gap-3 text-sm font-medium text-muted">
        <span
          className="size-2 animate-pulse rounded-full bg-brand"
          aria-hidden
        />
        {t("status.loading")}
      </div>
    </section>
  );
}
