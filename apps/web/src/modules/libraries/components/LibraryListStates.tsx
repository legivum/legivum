import { useTranslation } from "react-i18next";
import { Link } from "react-router";

import type { LibraryListItem } from "../api/libraryApi";

export function LibrariesPending() {
  const { t } = useTranslation();
  return (
    <div
      role="status"
      className="grid min-h-52 place-items-center rounded-2xl border border-line bg-paper/60 p-8 text-center text-muted"
    >
      {t("libraries.list.loading")}
    </div>
  );
}

export function ListError({ onRetry }: { onRetry: () => void }) {
  const { t } = useTranslation();
  return (
    <div role="alert" className="rounded-2xl border border-line bg-paper p-8">
      <h2 className="font-display text-2xl font-semibold text-ink">
        {t("libraries.list.errorTitle")}
      </h2>
      <p className="mt-3 leading-7 text-muted">
        {t("libraries.list.errorDescription")}
      </p>
      <button
        type="button"
        onClick={onRetry}
        className="mt-6 inline-flex min-h-11 items-center rounded-full bg-brand px-6 text-sm font-semibold text-brand-contrast focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-brand"
      >
        {t("libraries.list.retry")}
      </button>
    </div>
  );
}

export function EmptyLibraries() {
  const { t } = useTranslation();
  return (
    <div className="rounded-2xl border border-dashed border-line bg-paper/50 p-8 text-center sm:p-12">
      <h2 className="font-display text-3xl font-semibold text-ink">
        {t("libraries.list.emptyTitle")}
      </h2>
      <p className="mx-auto mt-3 max-w-lg leading-7 text-muted">
        {t("libraries.list.emptyDescription")}
      </p>
    </div>
  );
}

export function LibraryList({ items }: { items: readonly LibraryListItem[] }) {
  const { t } = useTranslation();
  return (
    <ul className="grid gap-4 sm:grid-cols-2">
      {items.map((library) => (
        <li
          key={library.id}
          className="min-w-0 rounded-2xl border border-line bg-paper/80 p-5 shadow-sm"
        >
          <div className="flex items-start justify-between gap-3">
            <Link
              to={`/libraries/${library.id}/books`}
              state={{ libraryName: library.name }}
              aria-label={t("libraries.list.open", { name: library.name })}
              className="min-w-0 rounded-sm focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-brand"
            >
              <h2 className="[overflow-wrap:anywhere] font-display text-xl font-semibold text-ink underline-offset-4 hover:underline">
                {library.name}
              </h2>
            </Link>
            <span className="shrink-0 rounded-full bg-brand-soft px-3 py-1 text-xs font-semibold text-brand">
              {library.role === "Owner"
                ? t("libraries.roles.owner")
                : library.role}
            </span>
          </div>
          {library.description === null ? (
            <p className="mt-3 text-sm italic text-muted">
              {t("libraries.list.noDescription")}
            </p>
          ) : (
            <p className="mt-3 whitespace-pre-wrap [overflow-wrap:anywhere] text-sm leading-6 text-muted">
              {library.description}
            </p>
          )}
          {library.role === "Owner" || library.role === "Admin" ? (
            <Link
              to={`/libraries/${library.id}/invitations`}
              state={{ libraryName: library.name }}
              className="mt-4 inline-flex min-h-11 items-center rounded-full border border-line bg-canvas px-4 text-sm font-semibold text-ink focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand"
            >
              {t("invitations.manage.open")}
            </Link>
          ) : null}
        </li>
      ))}
    </ul>
  );
}
