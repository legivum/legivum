import { useTranslation } from "react-i18next";
import { Link } from "react-router";

export function Component() {
  const { t } = useTranslation();

  return (
    <section className="auth text-center">
      <div>
        <p className="text-sm font-semibold text-brand">
          {t("errors.notFoundCode")}
        </p>
        <h1 className="t-title mt-2">{t("errors.notFoundTitle")}</h1>
        <p className="t-muted mx-auto mt-3 max-w-lg">
          {t("errors.notFoundDescription")}
        </p>
        <Link className="btn btn--primary mt-6" to="/">
          {t("actions.returnHome")}
        </Link>
      </div>
    </section>
  );
}
