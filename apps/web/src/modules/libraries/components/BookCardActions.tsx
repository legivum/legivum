import { useState } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { promoteCatalogEntry, type BookListItem } from "../api/libraryApi";

export function BookCardActions({
  client,
  libraryId,
  book,
  isInstanceAdmin,
  onPromoted,
  onEdit,
}: Readonly<{
  client: LegivumApiClient;
  libraryId: string;
  book: BookListItem;
  isInstanceAdmin: boolean;
  onPromoted: () => Promise<boolean>;
  onEdit: () => void;
}>) {
  const { t } = useTranslation();
  const [pending, setPending] = useState(false);
  const [message, setMessage] = useState<string | null>(null);

  // A copy bound to the shared catalog is never promoted from here, and a local
  // entry that already carries a shared edition has nothing left to promote.
  const boundToSharedCatalog = book.scope === "Shared";
  const isPromoted = book.sharedEditionId !== null;
  const showBadge = boundToSharedCatalog || isPromoted;
  const showPromotion = !boundToSharedCatalog && isInstanceAdmin;
  const showEdit = !boundToSharedCatalog && book.canEditMetadata;
  if (!showBadge && !showPromotion && !showEdit) return null;

  const promote = async () => {
    setMessage(null);
    setPending(true);
    const outcome = await promoteCatalogEntry(
      client,
      libraryId,
      book.catalogEntryId,
    );
    if (outcome.kind === "promoted") {
      const refreshed = await onPromoted();
      setMessage(
        refreshed
          ? t("books.card.promoteSuccess")
          : t("books.card.promoteRefreshError"),
      );
    } else if (outcome.kind !== "unauthorized") {
      setMessage(
        outcome.kind === "forbidden"
          ? t("books.card.promoteForbidden")
          : outcome.kind === "not-found"
            ? t("books.card.promoteNotFound")
            : t("books.card.promoteError"),
      );
    }
    setPending(false);
  };

  return (
    <div className="mt-2 min-w-0">
      <div className="flex flex-wrap items-center gap-2">
        {showEdit ? (
          <button
            type="button"
            onClick={onEdit}
            className="inline-flex min-h-11 items-center rounded-full border border-line bg-paper px-4 text-xs font-semibold text-ink shadow-sm focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand"
          >
            {t("books.card.edit")}
          </button>
        ) : null}
        {showBadge ? (
          <span className="rounded-full bg-brand-soft px-3 py-1 text-xs font-semibold text-brand">
            {t("books.card.sharedBadge")}
          </span>
        ) : null}
        {showPromotion ? (
          <button
            type="button"
            disabled={isPromoted || pending}
            aria-busy={pending}
            onClick={() => void promote()}
            className="inline-flex min-h-11 items-center rounded-full border border-line bg-paper px-4 text-xs font-semibold text-ink shadow-sm focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand disabled:opacity-70"
          >
            {pending ? t("books.card.promoting") : t("books.card.promote")}
          </button>
        ) : null}
      </div>
      {message === null ? null : (
        <p role="status" className="mt-2 text-xs leading-5 text-muted">
          {message}
        </p>
      )}
    </div>
  );
}
