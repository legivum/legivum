import { useTranslation } from "react-i18next";

import {
  openReadingId,
  ToReadMenuItem,
  useStartReading,
  useToReadActions,
  type ReadingState,
  type ToReadIndex,
} from "../../reading";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { useHasServer } from "../../identity-access";
import {
  Menu,
  MenuItem,
  MenuLabel,
  MenuLink,
  MenuSeparator,
} from "../../../shared/ui/Menu";
import { useToast } from "../../../shared/ui/toastContext";
import { promoteCatalogEntry, type BookListItem } from "../api/libraryApi";

// Everything a reader can do with one book from the shelf, behind one button.
// Actions complete in place and confirm with a short notice.
export function BookMenu({
  client,
  libraryId,
  libraryName,
  book,
  isInstanceAdmin,
  readingState,
  readingReady,
  toRead,
  onEdit,
  onEditCover,
  onCategorize,
  onPromoted,
  onReadingChanged,
}: Readonly<{
  client: LegivumApiClient;
  libraryId: string;
  libraryName: string | null;
  book: BookListItem;
  isInstanceAdmin: boolean;
  readingState: ReadingState | null;
  readingReady: boolean;
  toRead: ToReadIndex;
  onEdit: () => void;
  onEditCover: () => void;
  onCategorize: () => void;
  onPromoted: () => Promise<boolean>;
  onReadingChanged: () => void;
}>) {
  const { t } = useTranslation();
  const notify = useToast();
  const hasServer = useHasServer();
  const startReading = useStartReading(client);
  const { findFinished } = useToReadActions(client);
  const openId = openReadingId(readingState);
  const hasCompleted = readingState?.hasCompleted === true;
  // A copy bound to the shared catalog is never promoted from here, and a
  // local entry that already carries a shared edition has nothing to promote.
  const boundToSharedCatalog = book.scope === "Shared";
  const canPromote =
    !boundToSharedCatalog && isInstanceAdmin && book.sharedEditionId === null;
  const canEdit = !boundToSharedCatalog && book.canEditMetadata;
  const inSharedCatalog = boundToSharedCatalog || book.sharedEditionId !== null;
  const copyPath = `/libraries/${libraryId}/copies/${book.id}`;

  const start = async (status: "Reading" | "Completed") => {
    const outcome = await startReading(
      {
        targetKind: "LibraryCatalogEntry",
        targetId: book.catalogEntryId,
        copyId: book.id,
      },
      status,
    );
    if (outcome.kind === "created") {
      onReadingChanged();
      if (status === "Reading") {
        notify(t("reading.start.started", { title: book.title }), {
          label: t("reading.start.open"),
          to: `/reading/${outcome.readingId}`,
        });
        return;
      }
      // One notice for all that follows from finishing a book.
      const offList = await findFinished(outcome.attemptId);
      const rate = { label: t("reading.rating.rate"), to: copyPath };
      if (offList === null) {
        notify(t("reading.start.markedRead", { title: book.title }), rate);
      } else {
        notify(t("toRead.markedRead", { title: book.title }), [
          rate,
          offList.undo,
        ]);
      }
    } else if (outcome.kind === "failed") {
      notify(outcome.message);
    }
  };

  const promote = async () => {
    const outcome = await promoteCatalogEntry(
      client,
      libraryId,
      book.catalogEntryId,
    );
    if (outcome.kind === "promoted") {
      const refreshed = await onPromoted();
      notify(
        refreshed
          ? t("books.card.promoteSuccess")
          : t("books.card.promoteRefreshError"),
      );
    } else if (outcome.kind !== "unauthorized") {
      notify(
        outcome.kind === "forbidden"
          ? t("books.card.promoteForbidden")
          : outcome.kind === "not-found"
            ? t("books.card.promoteNotFound")
            : t("books.card.promoteError"),
      );
    }
  };

  return (
    <Menu label={t("ui.bookActions", { title: book.title })}>
      {inSharedCatalog ? (
        <MenuLabel>{t("books.card.sharedBadge")}</MenuLabel>
      ) : null}
      {openId !== null ? (
        <MenuLink icon="bookmark" to={`/reading/${openId}`}>
          {t("reading.start.open")}
        </MenuLink>
      ) : (
        <>
          <MenuItem
            icon="bookmark"
            disabled={!readingReady}
            onSelect={() => void start("Reading")}
          >
            {hasCompleted ? t("reading.start.reread") : t("reading.start.read")}
          </MenuItem>
          {hasCompleted ? null : (
            <MenuItem
              icon="check"
              disabled={!readingReady}
              onSelect={() => void start("Completed")}
            >
              {t("reading.start.completed")}
            </MenuItem>
          )}
        </>
      )}
      <ToReadMenuItem
        client={client}
        index={toRead}
        workId={book.workId}
        catalogEntryId={book.catalogEntryId}
        title={book.title}
      />
      <MenuSeparator />
      <MenuLink icon="book" to={copyPath} state={{ libraryName }}>
        {t("books.card.manageCopy")}
      </MenuLink>
      <MenuItem icon="image" onSelect={onEditCover}>
        {t("books.cover.manage")}
      </MenuItem>
      {hasServer && book.canEditMetadata ? (
        <MenuItem icon="tag" onSelect={onCategorize}>
          {t("categories.title")}
        </MenuItem>
      ) : null}
      {canEdit ? (
        <MenuItem icon="pencil" onSelect={onEdit}>
          {t("books.card.edit")}
        </MenuItem>
      ) : null}
      {canPromote ? (
        <MenuItem icon="share" onSelect={() => void promote()}>
          {t("books.card.promote")}
        </MenuItem>
      ) : null}
    </Menu>
  );
}
