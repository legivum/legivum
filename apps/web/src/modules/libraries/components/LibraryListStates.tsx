import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link } from "react-router";

import { useLocalDataStore } from "../../../offline";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { Icon } from "../../../shared/ui/Icon";
import { useHasServer } from "../../identity-access";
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
  // Alone there are no roles and nobody to invite.
  const hasServer = useHasServer();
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
            {hasServer ? (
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
            ) : null}
          </div>
        </li>
      ))}
    </ul>
  );
}

const SHORTCUT_LIMIT = 6;

// The first libraries as quick links, for the home screen. Without a
// connection they come from the copy saved on this device.
export function LibraryShortcuts({
  client,
}: Readonly<{ client: LegivumApiClient }>) {
  const { t } = useTranslation();
  const { status, store, revision, leaseRevision } = useLocalDataStore();
  const [items, setItems] = useState<readonly LibraryListItem[] | null>(null);
  const [failure, setFailure] = useState<"unavailable" | "error" | null>(null);
  // `null` once the device turned out to have no readable copy.
  const [saved, setSaved] = useState<
    readonly LibraryListItem[] | null | undefined
  >(undefined);

  useEffect(() => {
    let active = true;
    const load = () => {
      void listLibraries(client).then((outcome) => {
        if (!active) return;
        if (outcome.kind === "ok") {
          setItems(outcome.items.slice(0, SHORTCUT_LIMIT));
          setFailure(null);
        } else
          setFailure(outcome.kind === "unavailable" ? "unavailable" : "error");
      });
    };
    load();
    window.addEventListener("online", load);
    return () => {
      active = false;
      window.removeEventListener("online", load);
    };
  }, [client]);

  useEffect(() => {
    if (failure !== "unavailable" || store === null) return;
    let active = true;
    // Reads through the access lease: an ended lease yields nothing.
    void store
      .readLibraryPage(null)
      .catch(() => null)
      .then((page) => {
        if (active) setSaved(page?.items.slice(0, SHORTCUT_LIMIT) ?? null);
      });
    return () => {
      active = false;
    };
  }, [failure, leaseRevision, revision, store]);

  if (failure !== null) {
    const readingSaved =
      failure === "unavailable" &&
      (status === "opening" || (store !== null && saved === undefined));
    if (failure === "unavailable" && store !== null && saved?.length)
      return <LibraryList items={saved} />;
    if (!readingSaved)
      return (
        <p className="status-text">{t("libraries.list.errorDescription")}</p>
      );
  }
  if (items === null || failure !== null) {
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
