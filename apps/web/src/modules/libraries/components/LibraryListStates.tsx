import { useTranslation } from "react-i18next";
import { Link } from "react-router";

import type { LibraryListItem } from "../api/libraryApi";

export function LibrariesPending() {
  const { t } = useTranslation();
  return (
    <div role="status" className="pending-state text-muted">
      {t("libraries.list.loading")}
    </div>
  );
}

export function ListError({ onRetry }: { onRetry: () => void }) {
  const { t } = useTranslation();
  return (
    <div role="alert" className="error-state">
      <h2>{t("libraries.list.errorTitle")}</h2>
      <p>{t("libraries.list.errorDescription")}</p>
      <button type="button" onClick={onRetry} className="button-primary mt-6">
        {t("libraries.list.retry")}
      </button>
    </div>
  );
}

export function EmptyLibraries() {
  const { t } = useTranslation();
  return (
    <div className="empty-state">
      <h2>{t("libraries.list.emptyTitle")}</h2>
      <p>{t("libraries.list.emptyDescription")}</p>
    </div>
  );
}

export function LibraryList({ items }: { items: readonly LibraryListItem[] }) {
  const { t } = useTranslation();
  return (
    <ul className="library-list">
      {items.map((library) => (
        <li key={library.id} className="library-record min-w-0">
          <div className="flex items-start justify-between gap-3">
            <Link
              to={`/libraries/${library.id}/books`}
              state={{ libraryName: library.name }}
              aria-label={t("libraries.list.open", { name: library.name })}
              className="min-w-0 rounded-sm focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-brand"
            >
              <h2 className="library-record__title underline-offset-4 hover:underline">
                {library.name}
              </h2>
            </Link>
            <span className="library-role">
              {library.role === "Owner"
                ? t("libraries.roles.owner")
                : library.role}
            </span>
          </div>
          {library.description === null ? (
            <p className="library-record__description italic">
              {t("libraries.list.noDescription")}
            </p>
          ) : (
            <p className="library-record__description">{library.description}</p>
          )}
          {library.role === "Owner" || library.role === "Admin" ? (
            <Link
              to={`/libraries/${library.id}/invitations`}
              state={{ libraryName: library.name }}
              className="text-link library-record__actions"
            >
              {t("invitations.manage.open")}
            </Link>
          ) : null}
        </li>
      ))}
    </ul>
  );
}
