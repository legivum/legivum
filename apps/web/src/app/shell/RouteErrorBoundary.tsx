import { useTranslation } from "react-i18next";
import { isRouteErrorResponse, Link, useRouteError } from "react-router";

export function RouteErrorBoundary() {
  const { t } = useTranslation();
  const error = useRouteError();
  const isNotFound = isRouteErrorResponse(error) && error.status === 404;

  return (
    <main className="grid min-h-dvh place-items-center bg-canvas px-5 text-ink">
      <section className="max-w-lg text-center" aria-labelledby="error-title">
        <p className="mb-3 text-sm font-semibold text-brand">
          {isNotFound ? t("errors.notFoundCode") : t("errors.unexpectedCode")}
        </p>
        <h1 id="error-title" className="t-title">
          {isNotFound ? t("errors.notFoundTitle") : t("errors.unexpectedTitle")}
        </h1>
        <p className="t-muted mt-3">
          {isNotFound
            ? t("errors.notFoundDescription")
            : t("errors.unexpectedDescription")}
        </p>
        <Link className="btn btn--primary mt-8" to="/">
          {t("actions.returnHome")}
        </Link>
      </section>
    </main>
  );
}
