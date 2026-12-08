import { useTranslation } from "react-i18next";

export function RoutePending() {
  const { t } = useTranslation();

  return (
    <section className="pending-state min-h-[60dvh]" role="status">
      {t("status.loading")}
    </section>
  );
}
