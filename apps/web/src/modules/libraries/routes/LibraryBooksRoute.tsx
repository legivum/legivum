import {
  useCallback,
  useEffect,
  useEffectEvent,
  useRef,
  useState,
  type CSSProperties,
} from "react";
import { useTranslation } from "react-i18next";
import {
  Link,
  Navigate,
  NavigationType,
  useLocation,
  useNavigationType,
  useParams,
} from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { BookCover } from "../../../shared/ui/BookCover";
import { clothClass, spineStyle } from "../../../shared/ui/bookCloth";
import { Dialog } from "../../../shared/ui/Dialog";
import { Icon } from "../../../shared/ui/Icon";
import {
  Menu,
  MenuItem,
  MenuLink,
  MenuSeparator,
} from "../../../shared/ui/Menu";
import { PageHeader } from "../../../shared/ui/PageHeader";
import {
  OfflineEmptyState,
  OfflineSavedNotice,
  useLocalDataStore,
  type OfflineBookProjection,
} from "../../../offline";
import { useAuth } from "../../identity-access";
import {
  openReadingId,
  useReadingStates,
  useToReadWorks,
  type ReadingState,
} from "../../reading";
import {
  bookListSorts,
  listLibraryBooks,
  type BookListItem,
  type BookListSort,
  type CopyLifecycleState,
} from "../api/libraryApi";
import { BookCoverEditor } from "../components/BookCoverEditor";
import { BookMenu } from "../components/BookMenu";
import { BookMetadataEditor } from "../components/BookMetadataEditor";
import { ManualBookForm } from "../components/ManualBookForm";
import { PrivateBookCover, type BookSide, type KnownPhoto } from "../../media";
import { SharedCatalogForm } from "../components/SharedCatalogForm";
import {
  FEWEST_IN_ROW,
  MOST_IN_ROW,
  useLibraryDensity,
} from "../state/useLibraryDensity";
import { forgetList, leaveList, leftList } from "../state/libraryListMemory";
import {
  mayEditBooks,
  mayManageMembers,
  readLibraryState,
  useLibrarySummary,
} from "../state/useLibrarySummary";

type ListState =
  "loading" | "ready" | "error" | "unavailable" | "offline-empty";
type AddMode = "manual" | "shared";
type View = "covers" | "shelf";

const viewStorageKey = "legivum.libraryView";
const sortStorageKey = "legivum.librarySort";

export function LibraryBooksRoute() {
  const { status, account, apiClient } = useAuth();
  const { libraryId } = useParams();
  const location = useLocation();
  const { libraryName, libraryRole } = readLibraryState(location.state);

  if (status === "loading") return <BooksPending />;
  if (status === "setup-required") return <Navigate to="/setup" replace />;
  if (status === "unauthenticated") return <Navigate to="/login" replace />;
  if (status === "error" || libraryId === undefined) {
    return <Navigate to="/libraries" replace />;
  }
  return (
    <AuthenticatedLibraryBooks
      client={apiClient}
      libraryId={libraryId}
      isInstanceAdmin={account?.isInstanceAdmin ?? false}
      {...(libraryName === undefined ? {} : { libraryName })}
      {...(libraryRole === undefined ? {} : { libraryRole })}
    />
  );
}

export function AuthenticatedLibraryBooks({
  client,
  libraryId,
  isInstanceAdmin,
  libraryName,
  libraryRole,
}: {
  client: LegivumApiClient;
  libraryId: string;
  isInstanceAdmin: boolean;
  libraryName?: string | undefined;
  libraryRole?: string | undefined;
}) {
  const { t } = useTranslation();
  const [sort, setSort] = useState<BookListSort>(readStoredSort);
  // Coming back from a book shows the list as it was left, already scrolled to
  // the same place, and then looks for changes.
  const navigationType = useNavigationType();
  const [left] = useState(() => {
    if (navigationType !== NavigationType.Pop) return undefined;
    const list = leftList(client, libraryId);
    return list?.sort === sort ? list : undefined;
  });
  const [items, setItems] = useState<readonly BookListItem[]>(
    left?.items ?? [],
  );
  const [nextCursor, setNextCursor] = useState<string | null>(
    left?.nextCursor ?? null,
  );
  // How many books a refresh has to bring back.
  const shown = useRef(left?.items.length ?? 0);
  const [listState, setListState] = useState<ListState>(
    left === undefined ? "loading" : "ready",
  );
  const [offline, setOffline] = useState(false);
  const [offlineFetchedAt, setOfflineFetchedAt] = useState<string | null>(null);
  const [copyState, setCopyState] = useState<CopyLifecycleState>(
    left?.copyState ?? "Active",
  );
  const [loadingMore, setLoadingMore] = useState(false);
  const [moreFailed, setMoreFailed] = useState(false);
  const [editingCatalogEntryId, setEditingCatalogEntryId] = useState<
    string | null
  >(null);
  const [editingCoverEntryId, setEditingCoverEntryId] = useState<string | null>(
    null,
  );
  const [coverRefreshVersion, setCoverRefreshVersion] = useState(0);
  const [adding, setAdding] = useState<AddMode | null>(null);
  const [view, setView] = useState<View>(readStoredView);
  const collection = useRef<HTMLDivElement>(null);
  const density = useLibraryDensity(collection);
  const requestVersion = useRef(0);
  // The list shown is still the one the reader left.
  const unchanged = useRef(left !== undefined);
  const summary = useLibrarySummary(
    client,
    libraryId,
    libraryName,
    libraryRole,
  );
  const {
    status: localStoreStatus,
    store,
    revision: localRevision,
    leaseRevision: localLeaseRevision,
  } = useLocalDataStore();

  const load = useCallback(
    async (
      cursor?: string,
      // What happens to the books on screen: gone at once, kept until there is
      // an answer, or kept even when the answer is a failure.
      visible: "replace" | "until-answered" | "keep" = "replace",
      localOnly = false,
    ) => {
      const version = ++requestVersion.current;
      let refreshed: {
        items: readonly BookListItem[];
        nextCursor: string | null;
      } | null = null;
      if (cursor === undefined && visible === "replace")
        setListState("loading");
      // Also while refreshing: the end of the list may be about to change.
      else setLoadingMore(true);
      setMoreFailed(false);
      const wanted =
        cursor === undefined && visible !== "replace" ? shown.current : 0;
      const outcome = localOnly
        ? { kind: "unavailable" as const }
        : await listLibraryBooks(client, libraryId, copyState, cursor, sort);
      if (version !== requestVersion.current) return false;
      // A refresh keeps as many books as there were, or the page would jump.
      if (outcome.kind === "ok") {
        const all = [...outcome.items];
        let next = outcome.nextCursor;
        while (all.length < wanted && next !== null) {
          const more = await listLibraryBooks(
            client,
            libraryId,
            copyState,
            next,
            sort,
          );
          if (version !== requestVersion.current) return false;
          if (more.kind !== "ok") {
            setLoadingMore(false);
            return false;
          }
          all.push(...more.items);
          next = more.nextCursor;
        }
        refreshed = { items: all, nextCursor: next };
      }
      if (outcome.kind !== "ok") {
        if (outcome.kind === "unavailable") {
          setOffline(true);
          let cached;
          try {
            cached = await store?.readBookPage(libraryId, copyState, null);
          } catch {
            cached = undefined;
          }
          if (version !== requestVersion.current) return false;
          setLoadingMore(false);
          if (cached !== null && cached !== undefined) {
            shown.current = cached.items.length;
            setItems(toBookListItems(cached.items));
            setNextCursor(cached.nextCursor);
            setOfflineFetchedAt(cached.fetchedAt);
            setListState("ready");
            return true;
          }
          if (cursor === undefined && visible !== "keep") {
            shown.current = 0;
            setItems([]);
            setNextCursor(null);
            setOfflineFetchedAt(null);
            setListState("offline-empty");
          } else if (cursor !== undefined) {
            setNextCursor(null);
          }
          return false;
        }
        setLoadingMore(false);
        if (cursor !== undefined) {
          // The books already here stay; the reader can try again.
          setMoreFailed(true);
          return false;
        }
        if (outcome.kind !== "unauthorized" && visible !== "keep") {
          setListState(
            outcome.kind === "forbidden" || outcome.kind === "not-found"
              ? "unavailable"
              : "error",
          );
        }
        return false;
      }
      try {
        // The saved copy has one order.
        if (sort === "Newest")
          await store?.replaceBookPage({
            cursor: cursor ?? null,
            fetchedAt: new Date().toISOString(),
            items: outcome.items,
            libraryId,
            nextCursor: outcome.nextCursor,
            state: copyState,
          });
      } catch {
        // Local cache failures must not turn a valid server response into an error.
      }
      if (version !== requestVersion.current) return false;
      const page = refreshed ?? outcome;
      setItems((current) => {
        if (cursor === undefined) return page.items;
        const here = new Set(current.map(({ id }) => id));
        return [...current, ...page.items.filter(({ id }) => !here.has(id))];
      });
      shown.current =
        (cursor === undefined ? 0 : shown.current) + page.items.length;
      setNextCursor(page.nextCursor);
      // Not before the books are here, or the end of the list would ask again.
      setLoadingMore(false);
      setOffline(false);
      setOfflineFetchedAt(null);
      setListState("ready");
      return true;
    },
    [client, copyState, libraryId, sort, store],
  );

  const refreshOffline = useEffectEvent(() => {
    if (offline) void load(undefined, "replace", true);
  });
  useEffect(() => {
    queueMicrotask(() => {
      refreshOffline();
    });
  }, [localLeaseRevision]);

  const refreshChangedData = useEffectEvent(() => {
    // Going back to "loading" would close an open menu or editor, and lose
    // what was being edited, whenever a background sync finishes.
    void load(
      undefined,
      listState === "ready" && !offline ? "until-answered" : "replace",
      offline,
    );
  });
  useEffect(() => {
    if (localRevision !== undefined && localRevision > 0)
      queueMicrotask(() => {
        refreshChangedData();
      });
  }, [localRevision]);

  useEffect(() => {
    if (localStoreStatus === "opening") return;
    const first = unchanged.current;
    unchanged.current = false;
    queueMicrotask(
      () => void load(undefined, first ? "until-answered" : "replace"),
    );
    return () => {
      requestVersion.current += 1;
    };
  }, [load, localStoreStatus]);

  useEffect(() => {
    const reloadOnline = () => {
      void load();
    };
    window.addEventListener("online", reloadOnline);
    return () => {
      window.removeEventListener("online", reloadOnline);
    };
  }, [load]);

  useEffect(() => {
    if (listState !== "ready") return;
    if (offline) forgetList(client, libraryId);
    else leaveList(client, libraryId, { copyState, sort, items, nextCursor });
  }, [
    client,
    copyState,
    items,
    libraryId,
    listState,
    nextCursor,
    offline,
    sort,
  ]);

  const refreshVisibleItems = useCallback(
    () => load(undefined, "keep"),
    [load],
  );

  const chooseView = (next: View) => {
    setView(next);
    try {
      window.localStorage.setItem(viewStorageKey, next);
    } catch {
      // The choice simply is not remembered.
    }
  };

  const chooseSort = (next: BookListSort) => {
    setSort(next);
    try {
      window.localStorage.setItem(sortStorageKey, next);
    } catch {
      // The choice simply is not remembered.
    }
  };

  // The library's name is shown only while its books are readable: when offline
  // access expires, the page no longer reveals which library this was. A reload
  // (switching Active/Archived) keeps the last settled answer, so the title
  // does not flicker back to the generic heading.
  const [settledList, setSettledList] = useState({
    libraryId,
    state: listState,
  });
  if (
    listState !== "loading" &&
    (settledList.state !== listState || settledList.libraryId !== libraryId)
  ) {
    setSettledList({ libraryId, state: listState });
  }
  const booksReadable =
    listState === "ready" ||
    (listState === "loading" &&
      settledList.libraryId === libraryId &&
      settledList.state === "ready");
  const showName = booksReadable && summary.name !== null;
  const title = showName ? summary.name : t("books.title");
  const navigationState = {
    libraryName: summary.name ?? undefined,
    libraryRole: summary.role ?? undefined,
  };

  return (
    <section className="page">
      {offline ||
      listState !== "ready" ||
      editingCatalogEntryId === null ? null : (
        <BookMetadataEditor
          client={client}
          libraryId={libraryId}
          catalogEntryId={editingCatalogEntryId}
          onClose={() => {
            setEditingCatalogEntryId(null);
          }}
          onUpdated={refreshVisibleItems}
        />
      )}
      {offline ||
      listState !== "ready" ||
      editingCoverEntryId === null ? null : (
        <BookCoverEditor
          client={client}
          libraryId={libraryId}
          catalogEntryId={editingCoverEntryId}
          book={coverEditorBook(items, editingCoverEntryId)}
          onClose={() => {
            setEditingCoverEntryId(null);
          }}
          onChanged={() => {
            setCoverRefreshVersion((version) => version + 1);
            void refreshVisibleItems();
          }}
        />
      )}
      {offline || adding === null ? null : (
        <Dialog
          title={
            adding === "manual"
              ? t("books.add.title")
              : t("books.add.sharedTitle")
          }
          wide={adding === "shared"}
          onClose={() => {
            setAdding(null);
          }}
        >
          {adding === "manual" ? (
            <ManualBookForm
              client={client}
              libraryId={libraryId}
              onCreated={load}
            />
          ) : (
            <SharedCatalogForm
              client={client}
              libraryId={libraryId}
              onCreated={load}
            />
          )}
        </Dialog>
      )}

      <PageHeader
        crumbs={[{ label: t("navigation.libraries"), to: "/libraries" }]}
        title={title}
        book={showName}
        actions={
          <>
            {offline ? null : (
              <Menu
                label={t("books.add.menu")}
                icon="plus"
                text={t("books.add.menu")}
                buttonClassName="btn btn--primary"
              >
                <MenuLink
                  icon="camera"
                  to={`/libraries/${libraryId}/intake`}
                  state={navigationState}
                >
                  {t("books.add.photos")}
                </MenuLink>
                <MenuLink
                  icon="scan"
                  to={`/libraries/${libraryId}/intake#isbn`}
                  state={navigationState}
                >
                  {t("books.add.scan")}
                </MenuLink>
                <MenuSeparator />
                <MenuItem
                  icon="edit"
                  onSelect={() => {
                    setAdding("manual");
                  }}
                >
                  {t("books.add.modeManual")}
                </MenuItem>
                <MenuItem
                  icon="library"
                  onSelect={() => {
                    setAdding("shared");
                  }}
                >
                  {t("books.add.modeShared")}
                </MenuItem>
              </Menu>
            )}
            <Menu label={t("books.libraryActions")}>
              <MenuItem
                icon="plus"
                disabled={density.inRow === FEWEST_IN_ROW}
                onSelect={() => {
                  density.step(-1);
                }}
              >
                {t("books.size.bigger")}
              </MenuItem>
              <MenuItem
                icon="minus"
                disabled={density.inRow === MOST_IN_ROW}
                onSelect={() => {
                  density.step(1);
                }}
              >
                {t("books.size.smaller")}
              </MenuItem>
              <MenuSeparator />
              <MenuLink
                icon="search"
                to={`/search?libraryId=${encodeURIComponent(libraryId)}`}
              >
                {t("books.searchLibrary")}
              </MenuLink>
              {!offline && mayEditBooks(summary.role)
                ? (["authors", "publishers"] as const).map((kind) => (
                    <MenuLink
                      key={kind}
                      icon="edit"
                      to={`/libraries/${libraryId}/${kind}`}
                      state={navigationState}
                    >
                      {t(`books.${kind}.open`)}
                    </MenuLink>
                  ))
                : null}
              {mayManageMembers(summary.role) ? (
                <MenuLink
                  icon="users"
                  to={`/libraries/${libraryId}/invitations`}
                  state={navigationState}
                >
                  {t("invitations.manage.open")}
                </MenuLink>
              ) : null}
            </Menu>
          </>
        }
      />

      <div ref={collection}>
        {offlineFetchedAt === null ? null : (
          <OfflineSavedNotice fetchedAt={offlineFetchedAt} />
        )}
        <div className="toolbar">
          <div
            className="segmented"
            role="group"
            aria-label={t("books.filters.label")}
          >
            {(["Active", "Archived"] as const).map((value) => (
              <button
                key={value}
                type="button"
                aria-pressed={copyState === value}
                onClick={() => {
                  setCopyState(value);
                }}
              >
                {value === "Active"
                  ? t("books.filters.active")
                  : t("books.filters.archived")}
              </button>
            ))}
          </div>
          <div
            className="segmented"
            role="group"
            aria-label={t("ui.views.label")}
          >
            {(["covers", "shelf"] as const).map((value) => (
              <button
                key={value}
                type="button"
                aria-pressed={view === value}
                onClick={() => {
                  chooseView(value);
                }}
              >
                <Icon name={value === "covers" ? "grid" : "shelf"} size={18} />
                {t(`ui.views.${value}`)}
              </button>
            ))}
          </div>
          {offline ? null : (
            <select
              className="input toolbar__order"
              aria-label={t("ui.orders.label")}
              value={sort}
              onChange={(event) => {
                chooseSort(event.target.value as BookListSort);
              }}
            >
              {bookListSorts.map((value) => (
                <option key={value} value={value}>
                  {t(`ui.orders.${value}`)}
                </option>
              ))}
            </select>
          )}
        </div>
        {listState === "loading" ? (
          <BooksPending />
        ) : listState === "error" ? (
          <BooksError onRetry={() => void load()} />
        ) : listState === "unavailable" ? (
          <BooksUnavailable />
        ) : listState === "offline-empty" ? (
          <OfflineEmptyState
            title={t("offline.booksEmptyTitle")}
            description={t("offline.booksEmptyDescription")}
            onRetry={() => void load()}
          />
        ) : items.length === 0 ? (
          <EmptyBooks
            archived={copyState === "Archived"}
            onAdd={
              offline
                ? undefined
                : () => {
                    setAdding("manual");
                  }
            }
            intakePath={`/libraries/${libraryId}/intake`}
          />
        ) : (
          <BookCollection
            view={view}
            inRow={density.inRow}
            items={items}
            client={client}
            libraryId={libraryId}
            libraryName={summary.name}
            isInstanceAdmin={isInstanceAdmin}
            onPromoted={refreshVisibleItems}
            onEdit={setEditingCatalogEntryId}
            onEditCover={setEditingCoverEntryId}
            coverRefreshVersion={coverRefreshVersion}
            readOnly={offline}
          />
        )}
        {listState === "ready" && nextCursor !== null && !offline ? (
          <MoreBooks
            key={nextCursor}
            loading={loadingMore}
            failed={moreFailed}
            onLoad={() => void load(nextCursor)}
          />
        ) : null}
      </div>
    </section>
  );
}

// Loads the next books before the reader gets to the end of the list. The
// button is for when that failed, and for keyboards.
function MoreBooks({
  loading,
  failed,
  onLoad,
}: Readonly<{ loading: boolean; failed: boolean; onLoad: () => void }>) {
  const { t } = useTranslation();
  const end = useRef<HTMLDivElement>(null);
  const loadNext = useEffectEvent(onLoad);
  useEffect(() => {
    if (failed || loading || end.current === null) return;
    const observer = new IntersectionObserver(
      (entries) => {
        if (entries.some(({ isIntersecting }) => isIntersecting)) loadNext();
      },
      { rootMargin: "1200px 0px" },
    );
    observer.observe(end.current);
    return () => {
      observer.disconnect();
    };
  }, [failed, loading]);
  return (
    <div ref={end} className="mt-8 grid justify-items-center gap-2">
      {failed ? (
        <p role="alert" className="status-text m-0">
          {t("books.moreFailed")}
        </p>
      ) : null}
      <button
        type="button"
        disabled={loading}
        aria-busy={loading}
        onClick={onLoad}
        className="btn btn--secondary"
      >
        {loading ? t("books.loadingMore") : t("books.loadMore")}
      </button>
    </div>
  );
}

function readStoredSort(): BookListSort {
  try {
    const stored = window.localStorage.getItem(sortStorageKey);
    return bookListSorts.find((value) => value === stored) ?? "Newest";
  } catch {
    return "Newest";
  }
}

function readStoredView(): View {
  try {
    return window.localStorage.getItem(viewStorageKey) === "shelf"
      ? "shelf"
      : "covers";
  } catch {
    return "covers";
  }
}

function BooksPending() {
  const { t } = useTranslation();
  return (
    <div role="status" className="pending-state">
      {t("books.loading")}
    </div>
  );
}

function EmptyBooks({
  archived,
  onAdd,
  intakePath,
}: {
  archived: boolean;
  onAdd: (() => void) | undefined;
  intakePath: string;
}) {
  const { t } = useTranslation();
  return (
    <div className="empty">
      <h2>
        {archived ? t("books.emptyArchivedTitle") : t("books.emptyTitle")}
      </h2>
      <p>
        {archived
          ? t("books.emptyArchivedDescription")
          : t("books.emptyDescription")}
      </p>
      {archived || onAdd === undefined ? null : (
        <div className="row mt-3 justify-center">
          <Link to={intakePath} className="btn btn--primary">
            <Icon name="scan" size={18} />
            {t("books.add.scan")}
          </Link>
          <button type="button" className="btn btn--secondary" onClick={onAdd}>
            {t("books.add.modeManual")}
          </button>
        </div>
      )}
    </div>
  );
}

function BooksError({ onRetry }: { onRetry: () => void }) {
  const { t } = useTranslation();
  return (
    <div role="alert" className="error-state">
      <h2>{t("books.errorTitle")}</h2>
      <p>{t("books.errorDescription")}</p>
      <button type="button" onClick={onRetry} className="btn btn--primary mt-3">
        {t("books.retry")}
      </button>
    </div>
  );
}

function BooksUnavailable() {
  const { t } = useTranslation();
  return (
    <div role="alert" className="error-state">
      <h2>{t("books.unavailableTitle")}</h2>
      <p>{t("books.unavailableDescription")}</p>
      <Link to="/libraries" className="btn btn--secondary mt-3">
        {t("navigation.libraries")}
      </Link>
    </div>
  );
}

function readingMark(state: ReadingState | null | undefined) {
  if (state === null || state === undefined) return null;
  if (openReadingId(state) !== null) return "reading" as const;
  return state.hasCompleted ? ("read" as const) : null;
}

// Older servers do not say, and then each book is asked for its photo.
function knownPhoto(
  book: BookListItem,
  side: BookSide,
): KnownPhoto | undefined {
  if ((book as Partial<BookListItem>).hasCover === undefined) return undefined;
  return {
    present: side === "spine" ? book.spineAspect != null : book.hasCover,
    revision: book.coverRevision ?? 0,
  };
}

function authorLine(book: BookListItem, unknown: string): string {
  return book.authors.length === 0 ? unknown : book.authors.join(", ");
}

function BookCollection({
  view,
  inRow,
  items,
  client,
  libraryId,
  libraryName,
  isInstanceAdmin,
  onPromoted,
  onEdit,
  onEditCover,
  coverRefreshVersion,
  readOnly,
}: {
  view: View;
  inRow: number;
  items: readonly BookListItem[];
  client: LegivumApiClient;
  libraryId: string;
  libraryName: string | null;
  isInstanceAdmin: boolean;
  onPromoted: () => Promise<boolean>;
  onEdit: (catalogEntryId: string) => void;
  onEditCover: (catalogEntryId: string) => void;
  coverRefreshVersion: number;
  readOnly: boolean;
}) {
  const { t } = useTranslation();
  const [readingVersion, setReadingVersion] = useState(0);
  const readingStates = useReadingStates(
    client,
    readOnly ? [] : items.map((book) => book.workId),
    readingVersion,
  );
  const toRead = useToReadWorks(client, !readOnly);
  const unknownAuthor = t("books.unknownAuthor");

  if (view === "shelf") {
    return (
      <ul
        className="shelf"
        style={{ "--shelf-scale": shelfScale(inRow) } as CSSProperties}
        aria-label={t("ui.views.shelf")}
      >
        {items.map((book) => {
          const mark = readingMark(readingStates.byWorkId.get(book.workId));
          const label = `${book.title}, ${authorLine(book, unknownAuthor)}${
            mark === null ? "" : `, ${t(`ui.mark.${mark}`)}`
          }`;
          const aspect =
            book.spineAspect == null ? null : Number(book.spineAspect);
          const spine = (
            <>
              <span className="spine__title">{book.title}</span>
              <span className="spine__author">{book.authors[0] ?? ""}</span>
              {aspect === null ? null : (
                <PrivateBookCover
                  client={client}
                  libraryId={libraryId}
                  catalogEntryId={book.catalogEntryId}
                  refreshVersion={coverRefreshVersion}
                  offline={readOnly}
                  side="spine"
                  known={knownPhoto(book, "spine")}
                />
              )}
              {mark === "reading" ? <span className="spine__ribbon" /> : null}
            </>
          );
          return (
            <li key={book.id}>
              {readOnly ? (
                <span
                  className={`spine ${clothClass(book.title, book.coverDesign)}`}
                  style={spineStyle(book.id, bookExtent(book), aspect)}
                  role="img"
                  aria-label={label}
                >
                  {spine}
                </span>
              ) : (
                <Link
                  to={`/libraries/${libraryId}/copies/${book.id}`}
                  state={{ libraryName, fromList: true }}
                  className={`spine ${clothClass(book.title, book.coverDesign)}`}
                  style={spineStyle(book.id, bookExtent(book), aspect)}
                  aria-label={label}
                  title={label}
                >
                  {spine}
                </Link>
              )}
            </li>
          );
        })}
      </ul>
    );
  }

  return (
    <ul
      className={`book-grid${inRow > 3 ? " book-grid--dense" : ""}${
        inRow > 4 ? " book-grid--densest" : ""
      }`}
      style={{ "--in-row": inRow } as CSSProperties}
    >
      {items.map((book) => {
        const titleId = `book-title-${book.id}`;
        const state = readingStates.byWorkId.get(book.workId) ?? null;
        const author = authorLine(book, unknownAuthor);
        const content = (
          <>
            <BookCover
              seed={book.title}
              design={book.coverDesign}
              title={book.title}
              author={author}
              format={book.format}
              mark={readingMark(state)}
            >
              <PrivateBookCover
                client={client}
                libraryId={libraryId}
                catalogEntryId={book.catalogEntryId}
                refreshVersion={coverRefreshVersion}
                offline={readOnly}
                known={knownPhoto(book, "front")}
              />
            </BookCover>
            <div className="book-card__text">
              <h2
                id={titleId}
                className={
                  hasLongWord(book.title)
                    ? "book-card__title book-card__title--tight"
                    : "book-card__title"
                }
              >
                {book.title}
              </h2>
              <span className="book-card__author">{author}</span>
            </div>
          </>
        );
        return (
          <li key={book.id} className="min-w-0">
            <article aria-labelledby={titleId} className="book-card">
              {readOnly ? (
                <div className="book-card__link">{content}</div>
              ) : (
                <Link
                  to={`/libraries/${libraryId}/copies/${book.id}`}
                  state={{ libraryName, fromList: true }}
                  className="book-card__link"
                >
                  {content}
                </Link>
              )}
              {readOnly ? null : (
                <div className="book-card__menu">
                  <BookMenu
                    client={client}
                    libraryId={libraryId}
                    libraryName={libraryName}
                    book={book}
                    isInstanceAdmin={isInstanceAdmin}
                    readingState={state}
                    readingReady={readingStates.isKnown(book.workId)}
                    toRead={toRead}
                    onEdit={() => {
                      onEdit(book.catalogEntryId);
                    }}
                    onEditCover={() => {
                      onEditCover(book.catalogEntryId);
                    }}
                    onPromoted={onPromoted}
                    onReadingChanged={() => {
                      setReadingVersion((version) => version + 1);
                    }}
                  />
                </div>
              )}
            </article>
          </li>
        );
      })}
    </ul>
  );
}

// A spine gets smaller more slowly than a cover, or its title is lost.
function shelfScale(inRow: number): number {
  return [1.25, 1, 0.8, 0.65][inRow - 2] ?? 1;
}

// Pages for print and e-books; audiobooks are sized by their running time.
function bookExtent(book: BookListItem): number | null {
  const pages = toCount(book.pageCount);
  if (pages !== null) return pages;
  const seconds = toCount(book.durationSeconds);
  return seconds === null ? null : Math.round((seconds / 3600) * 35);
}

function toCount(value: number | string | null | undefined): number | null {
  if (value === null || value === undefined) return null;
  const count = Number(value);
  return Number.isFinite(count) && count > 0 ? count : null;
}

function hasLongWord(title: string): boolean {
  return title.split(/\s+/u).some((word) => Array.from(word).length > 12);
}

function coverEditorBook(
  items: readonly BookListItem[],
  catalogEntryId: string,
): { title: string; author?: string } {
  const book = items.find((item) => item.catalogEntryId === catalogEntryId);
  if (book === undefined) return { title: "" };
  return book.authors.length === 0
    ? { title: book.title }
    : { title: book.title, author: book.authors.join(", ") };
}

function toBookListItems(
  items: readonly OfflineBookProjection[],
): readonly BookListItem[] {
  return items.map((item) => ({
    ...item,
    authors: [...item.authors],
    translators: [...item.translators],
    pageCount: item.pageCount ?? null,
    durationSeconds: item.durationSeconds ?? null,
    coverDesign: item.coverDesign ?? null,
    // Photos are not kept on the device.
    hasCover: false,
  }));
}
