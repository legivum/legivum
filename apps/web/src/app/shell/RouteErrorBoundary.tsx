import { useTranslation } from "react-i18next";
import { isRouteErrorResponse, Link, useRouteError } from "react-router";

export function RouteErrorBoundary() {
  const { t } = useTranslation();
  const error = useRouteError();
  const isNotFound = isRouteErrorResponse(error) && error.status === 404;

  return (
    <main className="grid min-h-dvh place-items-center bg-canvas px-5 text-ink">
      <section className="max-w-lg text-center" aria-labelledby="error-title">
        <p className="mb-3 text-sm font-semibold uppercase tracking-eyebrow text-brand">
          {isNotFound ? t("errors.notFoundCode") : t("errors.unexpectedCode")}
        </p>
        <h1
          id="error-title"
          className="font-display text-4xl font-semibold tracking-tight"
        >
          {isNotFound ? t("errors.notFoundTitle") : t("errors.unexpectedTitle")}
        </h1>
        <p className="mt-4 leading-7 text-muted">
          {isNotFound
            ? t("errors.notFoundDescription")
            : t("errors.unexpectedDescription")}
        </p>
        <Link
          className="mt-8 inline-flex min-h-11 items-center justify-center rounded-full bg-brand px-6 text-sm font-semibold text-brand-contrast transition-transform hover:-translate-y-0.5 focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-brand"
          to="/"
        >
          {t("actions.returnHome")}
        </Link>
      </section>
    </main>
  );
}
