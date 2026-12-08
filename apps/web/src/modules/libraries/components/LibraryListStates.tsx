import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { Icon } from "../../../shared/ui/Icon";
import { listLibraries, type LibraryListItem } from "../api/libraryApi";
import { canManageMembers } from "../state/useLibrarySummary";

export function LibrariesPending() {
  const { t } = useTranslation();
  return (
    <div role="status" className="pending-state">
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
      <button type="button" onClick={onRetry} className="btn btn--primary mt-3">
        {t("libraries.list.retry")}
      </button>
    </div>
  );
}

export function EmptyLibraries({
  onCreate,
}: {
  onCreate: (() => void) | undefined;
}) {
  const { t } = useTranslation();
  return (
    <div className="empty">
      <h2>{t("libraries.list.emptyTitle")}</h2>
      <p>{t("libraries.list.emptyDescription")}</p>
      {onCreate === undefined ? null : (
        <button
          type="button"
          className="btn btn--primary mt-3"
          onClick={onCreate}
        >
          <Icon name="plus" size={18} />
          {t("libraries.create.open")}
        </button>
      )}
    </div>
  );
}

export function LibraryList({ items }: { items: readonly LibraryListItem[] }) {
  const { t } = useTranslation();
  return (
    <ul className="item-list">
      {items.map((library) => (
        <li key={library.id}>
          <div className="item-row item-row--link">
            <span className="item-row__thumb" aria-hidden>
              <Icon name="library" size={28} className="text-muted" />
            </span>
            <div className="min-w-0">
              <h2 className="item-row__title">
                <Link
                  to={`/libraries/${library.id}/books`}
                  state={{
                    libraryName: library.name,
                    libraryRole: library.role,
                  }}
                >
                  {library.name}
                </Link>
              </h2>
              {library.activeBookCount == null &&
              library.description === null ? null : (
                <p className="item-row__meta line-clamp-2">
                  {library.activeBookCount == null ? null : (
                    <span className="font-semibold text-ink">
                      {t("libraries.bookCount", {
                        count: library.activeBookCount,
                      })}
                    </span>
                  )}
                  {library.activeBookCount != null &&
                  library.description !== null
                    ? " · "
                    : null}
                  {library.description}
                </p>
              )}
            </div>
            <div className="item-row__end">
              <span className="marker">
                {t(`libraries.roles.${library.role.toLowerCase()}`, {
                  defaultValue: library.role,
                })}
              </span>
              {canManageMembers(library.role) ? (
                <Link
                  to={`/libraries/${library.id}/invitations`}
                  state={{ libraryName: library.name }}
                  className="btn btn--ghost btn--icon"
                  aria-label={t("invitations.manage.openFor", {
                    name: library.name,
                  })}
                  title={t("invitations.manage.open")}
                >
                  <Icon name="users" />
                </Link>
              ) : null}
            </div>
          </div>
        </li>
      ))}
    </ul>
  );
}

// The first libraries as quick links, for the home screen.
export function LibraryShortcuts({
  client,
}: Readonly<{ client: LegivumApiClient }>) {
  const { t } = useTranslation();
  const [items, setItems] = useState<readonly LibraryListItem[] | null>(null);
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    let active = true;
    void listLibraries(client).then((outcome) => {
      if (!active) return;
      if (outcome.kind === "ok") setItems(outcome.items.slice(0, 6));
      else setFailed(true);
    });
    return () => {
      active = false;
    };
  }, [client]);

  if (failed) {
    return (
      <p className="status-text">{t("libraries.list.errorDescription")}</p>
    );
  }
  if (items === null) {
    return (
      <p role="status" className="status-text">
        {t("libraries.list.loading")}
      </p>
    );
  }
  if (items.length === 0) {
    return (
      <div className="empty">
        <h3 className="t-h3">{t("libraries.list.emptyTitle")}</h3>
        <p>{t("libraries.list.emptyDescription")}</p>
        <Link to="/libraries" className="btn btn--primary mt-2">
          {t("libraries.create.open")}
        </Link>
      </div>
    );
  }
  return <LibraryList items={items} />;
}
