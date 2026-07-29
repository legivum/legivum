import { useTranslation } from "react-i18next";
import { Link } from "react-router";

export function Component() {
  const { t } = useTranslation();

  return (
    <section className="mx-auto grid min-h-[calc(100dvh-5rem)] max-w-3xl place-items-center px-5 py-20 text-center">
      <div>
        <p className="text-sm font-semibold uppercase tracking-eyebrow text-brand">
          {t("errors.notFoundCode")}
        </p>
        <h1 className="mt-4 font-display text-5xl font-semibold tracking-tight">
          {t("errors.notFoundTitle")}
        </h1>
        <p className="mx-auto mt-5 max-w-lg leading-7 text-muted">
          {t("errors.notFoundDescription")}
        </p>
        <Link
          className="mt-8 inline-flex min-h-11 items-center justify-center rounded-full bg-brand px-6 text-sm font-semibold text-brand-contrast transition-transform hover:-translate-y-0.5 focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-brand"
          to="/"
        >
          {t("actions.returnHome")}
        </Link>
      </div>
    </section>
  );
}
