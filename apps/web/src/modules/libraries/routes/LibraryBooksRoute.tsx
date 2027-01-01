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
  useSearchParams,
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
import { useToast } from "../../../shared/ui/toastContext";
import {
  OfflineEmptyState,
  OfflineSavedNotice,
  useLocalDataStore,
  type OfflineBookProjection,
} from "../../../offline";
import { useAuth, useHasServer } from "../../identity-access";
import {
  openReadingId,
  useReadingStates,
  useToReadWorks,
  type ReadingState,
} from "../../reading";
import {
  listLibraryCategories,
  type LibraryCategory,
} from "../api/categoryApi";
import {
  bookListSorts,
  listLibraryBooks,
  WITHOUT_CATEGORY,
  type BookListItem,
  type BookListSort,
  type CopyLifecycleState,
} from "../api/libraryApi";
import { BookCoverEditor } from "../components/BookCoverEditor";
import { BookMenu } from "../components/BookMenu";
import { BookMetadataEditor } from "../components/BookMetadataEditor";
import { indented, inTreeOrder } from "../categoryTree";
import { CategoryDialog } from "../components/CategoryDialog";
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
  const notify = useToast();
  const location = useLocation();
  const [sort, setSort] = useState<BookListSort>(readStoredSort);
  // In the address, so that a book's category can lead here and back.
  const [search, setSearch] = useSearchParams();
  const categoryId = search.get("category");
  // Coming back from a book shows the list as it was left, already scrolled to
  // the same place, and then looks for changes.
  const navigationType = useNavigationType();
  const [left] = useState(() => {
    if (navigationType !== NavigationType.Pop) return undefined;
    const list = leftList(client, libraryId);
    return list?.sort === sort && list.categoryId === categoryId
      ? list
      : undefined;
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
  const hasServer = useHasServer();
  const summary = useLibrarySummary(
    client,
    libraryId,
    libraryName,
    libraryRole,
  );
  const organizes = hasServer && !offline && mayEditBooks(summary.role);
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
        : await listLibraryBooks(
            client,
            libraryId,
            copyState,
            cursor,
            sort,
            categoryId,
          );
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
            categoryId,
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
            cached = await store?.readBookList(libraryId, copyState);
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
        // The saved copy has one order and all books.
        if (sort === "Newest" && categoryId === null)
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
    [categoryId, client, copyState, libraryId, sort, store],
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
    else
      leaveList(client, libraryId, {
        copyState,
        sort,
        categoryId,
        items,
        nextCursor,
      });
  }, [
    categoryId,
    client,
    copyState,
    items,
    libraryId,
    listState,
    nextCursor,
    offline,
    sort,
  ]);

  const [categories, setCategories] = useState<readonly LibraryCategory[]>([]);
  const [booksWithout, setBooksWithout] = useState<number | null>(null);
  const loadCategories = useCallback(async () => {
    const found = await listLibraryCategories(client, libraryId);
    if (found === null) return;
    setCategories(found.items);
    setBooksWithout(found.booksWithout);
  }, [client, libraryId]);
  useEffect(() => {
    if (!offline) queueMicrotask(() => void loadCategories());
  }, [loadCategories, offline]);
  const afterAdding = () => {
    // The new book has no category yet, and is counted there.
    void loadCategories();
    return load();
  };
  const chooseCategory = (next: string | null) => {
    setSelection(null);
    setSearch(next === null ? {} : { category: next }, {
      replace: true,
      state: location.state as unknown,
    });
  };
  // The books being given categories, and those picked for it.
  const [categorizing, setCategorizing] = useState<
    readonly BookListItem[] | null
  >(null);
  const [selection, setSelection] = useState<ReadonlySet<string> | null>(null);
  const selected = items.filter((book) => selection?.has(book.id) === true);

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
      {offline || categorizing === null ? null : (
        <CategoryDialog
          client={client}
          libraryId={libraryId}
          books={categorizing}
          onClose={() => {
            setCategorizing(null);
          }}
          onSaved={() => {
            notify(t("categories.saved"));
            setCategorizing(null);
            setSelection(null);
            void loadCategories();
            if (categoryId !== null) void refreshVisibleItems();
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
              onCreated={afterAdding}
            />
          ) : (
            <SharedCatalogForm
              client={client}
              libraryId={libraryId}
              onCreated={afterAdding}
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
                {hasServer ? (
                  <>
                    <MenuItem
                      icon="library"
                      onSelect={() => {
                        setAdding("shared");
                      }}
                    >
                      {t("books.add.modeShared")}
                    </MenuItem>
                    <MenuLink
                      icon="list"
                      to={`/libraries/${libraryId}/import`}
                      state={navigationState}
                    >
                      {t("books.add.modeList")}
                    </MenuLink>
                  </>
                ) : null}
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
              {organizes && items.length > 0 ? (
                <MenuItem
                  icon="check"
                  onSelect={() => {
                    chooseView("covers");
                    setSelection(new Set());
                  }}
                >
                  {t("categories.select")}
                </MenuItem>
              ) : null}
              {organizes ? (
                <MenuLink
                  icon="tag"
                  to={`/libraries/${libraryId}/categories`}
                  state={navigationState}
                >
                  {t("categories.title")}
                </MenuLink>
              ) : null}
              {organizes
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
              {hasServer && mayManageMembers(summary.role) ? (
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
            <div className="flex w-full gap-2 sm:w-auto">
              {categories.length === 0 && categoryId === null ? null : (
                <select
                  className="input toolbar__order min-w-0 flex-1"
                  aria-label={t("categories.filter")}
                  value={categoryId ?? ""}
                  onChange={(event) => {
                    chooseCategory(event.target.value || null);
                  }}
                >
                  <option value="">{t("categories.all")}</option>
                  {booksWithout === null &&
                  categoryId !== WITHOUT_CATEGORY ? null : (
                    <option value={WITHOUT_CATEGORY}>
                      {booksWithout === null
                        ? t("categories.without")
                        : `${t("categories.without")} (${String(booksWithout)})`}
                    </option>
                  )}
                  {inTreeOrder(categories).map((place) => (
                    <option key={place.category.id} value={place.category.id}>
                      {`${indented(place)} (${String(place.category.totalBookCount)})`}
                    </option>
                  ))}
                </select>
              )}
              <select
                className="input toolbar__order min-w-0 flex-1"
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
            </div>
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
        ) : items.length === 0 && categoryId !== null && !offline ? (
          <div className="empty">
            <h2>
              {categoryId === WITHOUT_CATEGORY
                ? t("categories.allHaveOne")
                : t("categories.emptyTitle")}
            </h2>
            <button
              type="button"
              className="btn btn--secondary mt-3"
              onClick={() => {
                chooseCategory(null);
              }}
            >
              {t("categories.showAll")}
            </button>
          </div>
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
            libraryPath={`/libraries/${libraryId}`}
            navigationState={navigationState}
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
            onCategorize={(book) => {
              setCategorizing([book]);
            }}
            selection={offline ? null : selection}
            onToggle={(book) => {
              const next = new Set(selection);
              if (!next.delete(book.id)) next.add(book.id);
              setSelection(next);
            }}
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
      {offline || selection === null ? null : (
        <SelectionBar
          count={selected.length}
          onCancel={() => {
            setSelection(null);
          }}
          onGive={() => {
            setCategorizing(selected);
          }}
        />
      )}
    </section>
  );
}

// The server changes at most this many books in one step.
const MOST_SELECTED = 100;

function SelectionBar({
  count,
  onCancel,
  onGive,
}: Readonly<{ count: number; onCancel: () => void; onGive: () => void }>) {
  const { t } = useTranslation();
  return (
    <div className="panel sticky bottom-20 z-20 mt-4 flex flex-wrap items-center justify-between gap-3 lg:bottom-4">
      <p role="status" className="m-0 font-semibold">
        {count === 0
          ? t("categories.pick")
          : count > MOST_SELECTED
            ? t("categories.pickedTooMany", { maximum: MOST_SELECTED })
            : t("categories.picked", { count })}
      </p>
      <div className="flex gap-2">
        <button type="button" className="btn btn--secondary" onClick={onCancel}>
          {t("categories.cancel")}
        </button>
        <button
          type="button"
          className="btn btn--primary"
          disabled={count === 0 || count > MOST_SELECTED}
          onClick={onGive}
        >
          {t("categories.give")}
        </button>
      </div>
    </div>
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
  libraryPath,
  navigationState,
}: {
  archived: boolean;
  onAdd: (() => void) | undefined;
  libraryPath: string;
  navigationState: unknown;
}) {
  const { t } = useTranslation();
  const hasServer = useHasServer();
  if (archived || onAdd === undefined)
    return (
      <div className="empty">
        <h2>
          {archived ? t("books.emptyArchivedTitle") : t("books.emptyTitle")}
        </h2>
        <p>
          {archived
            ? t("books.emptyArchivedDescription")
            : t("books.emptyOfflineDescription")}
        </p>
      </div>
    );
  // The first thing a new reader sees, so it says what there is to choose.
  return (
    <section className="first-books" aria-labelledby="first-books-title">
      <h2 id="first-books-title" className="t-h2">
        {t("books.emptyTitle")}
      </h2>
      <p className="t-muted mt-1 mb-4">{t("books.emptyDescription")}</p>
      <ul className="first-books__ways">
        <li>
          <Link
            to={`${libraryPath}/intake`}
            state={navigationState}
            className="first-books__way"
          >
            <Icon name="camera" size={24} />
            <span>
              <strong>{t("books.first.photo")}</strong>
              <span>
                {t(
                  hasServer
                    ? "books.first.photoHint"
                    : "books.first.photoHintAlone",
                )}
              </span>
            </span>
          </Link>
        </li>
        {hasServer ? (
          <li>
            <Link
              to={`${libraryPath}/import`}
              state={navigationState}
              className="first-books__way"
            >
              <Icon name="list" size={24} />
              <span>
                <strong>{t("books.first.list")}</strong>
                <span>{t("books.first.listHint")}</span>
              </span>
            </Link>
          </li>
        ) : null}
        <li>
          <button type="button" className="first-books__way" onClick={onAdd}>
            <Icon name="edit" size={24} />
            <span>
              <strong>{t("books.first.type")}</strong>
              <span>{t("books.first.typeHint")}</span>
            </span>
          </button>
        </li>
      </ul>
      <Link
        to={`${libraryPath}/intake#isbn`}
        state={navigationState}
        className="link mt-4 inline-block"
      >
        {t("books.first.scan")}
      </Link>
    </section>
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
  onCategorize,
  selection,
  onToggle,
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
  onCategorize: (book: BookListItem) => void;
  /** The books picked so far; null when books open instead. */
  selection: ReadonlySet<string> | null;
  onToggle: (book: BookListItem) => void;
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
                  style={spineStyle(
                    book.id,
                    bookExtent(book),
                    aspect,
                    toCount(book.heightMillimetres),
                  )}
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
                  style={spineStyle(
                    book.id,
                    bookExtent(book),
                    aspect,
                    toCount(book.heightMillimetres),
                  )}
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
              ) : selection !== null ? (
                <label className="book-card__link book-card__link--pick">
                  <input
                    type="checkbox"
                    aria-labelledby={titleId}
                    checked={selection.has(book.id)}
                    onChange={() => {
                      onToggle(book);
                    }}
                  />
                  {content}
                </label>
              ) : (
                <Link
                  to={`/libraries/${libraryId}/copies/${book.id}`}
                  state={{ libraryName, fromList: true }}
                  className="book-card__link"
                >
                  {content}
                </Link>
              )}
              {readOnly || selection !== null ? null : (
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
                    onCategorize={() => {
                      onCategorize(book);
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
    // Older lists do not say; then the device looks whether it has one.
    hasCover: item.hasCover ?? (undefined as unknown as boolean),
    coverRevision: item.coverRevision ?? null,
    spineAspect: item.spineAspect ?? null,
  }));
}
