import { useCallback, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { Navigate, useLocation, useParams } from "react-router";

import { useAuth, useHasServer } from "../../identity-access";
import { useLibrarySummary } from "../../libraries";
import {
  LocalStorePausedError,
  useLocalDataStore,
  type IntakeDraftV1,
  useIsOffline,
} from "../../../offline";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { Icon, type IconName } from "../../../shared/ui/Icon";
import { PageHeader } from "../../../shared/ui/PageHeader";
import { useLookupChoice } from "../../../local/internet/lookupChoice";
import { DraftReviewCard } from "../components/DraftReviewCard";
import { LookupChoice } from "../components/LookupChoice";
import { ManualDraftForm } from "../components/ManualDraftForm";
import { IsbnDraftForm } from "../components/IsbnDraftForm";
import { SharedDraftForm } from "../components/SharedDraftForm";
import { addAllReadyDrafts, type BatchIntakeResult } from "../batchIntake";
import {
  defaultIntakeSessionDefaults,
  type IntakeSessionDefaults,
} from "../candidateToDraft";
import {
  noPhotos,
  saveBookPhotos,
  type BookPhotos,
} from "../find/addFoundBook";
import { FindBookForm, type FindBookHandle } from "../find/FindBookForm";
import { LocationPicker } from "../components/LocationPicker";
import { useLibraryLocations } from "../locations/useLibraryLocations";

const noDrafts: readonly IntakeDraftV1[] = [];

type Method = "find" | "isbn" | "manual" | "shared";
const methods: readonly Method[] = ["find", "isbn", "manual", "shared"];
const methodIcons: Record<Method, IconName> = {
  find: "camera",
  isbn: "scan",
  manual: "edit",
  shared: "library",
};

export function BookIntakeRoute() {
  const { status, apiClient } = useAuth();
  const { libraryId } = useParams();
  const location = useLocation();

  if (status === "loading") return <IntakePending />;
  if (status === "setup-required") return <Navigate to="/setup" replace />;
  if (status === "unauthenticated") return <Navigate to="/login" replace />;
  if (
    status === "error" ||
    libraryId === undefined ||
    !/^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/iu.test(
      libraryId,
    )
  ) {
    return <Navigate to="/libraries" replace />;
  }
  const libraryName = readLibraryName(location.state);
  return (
    <ScopedAuthenticatedBookIntake
      client={apiClient}
      libraryId={libraryId}
      {...(libraryName === undefined ? {} : { libraryName })}
    />
  );
}

export function ScopedAuthenticatedBookIntake(
  props: Readonly<{
    client: LegivumApiClient;
    libraryId: string;
    libraryName?: string | undefined;
  }>,
) {
  return <AuthenticatedBookIntake key={props.libraryId} {...props} />;
}

function AuthenticatedBookIntake({
  client,
  libraryId,
  libraryName,
}: Readonly<{
  client: LegivumApiClient;
  libraryId: string;
  libraryName?: string | undefined;
}>) {
  const { t } = useTranslation();
  const hasServer = useHasServer();
  const lookups = useLookupChoice();
  // Without a server the phone asks by itself, once its owner agreed.
  const canLookUp = hasServer || lookups === "on";
  const summary = useLibrarySummary(client, libraryId, libraryName);
  const [method, setMethod] = useState<Method>(() =>
    window.location.hash === "#isbn" ? "isbn" : "find",
  );
  const { status: storeStatus, store, serverMutations } = useLocalDataStore();
  const isOffline = useIsOffline();
  const canAdd = serverMutations !== "blocked" && !isOffline;
  const [storedDrafts, setDrafts] = useState<readonly IntakeDraftV1[]>([]);
  const [loading, setLoading] = useState(true);
  const [storageError, setStorageError] = useState(false);
  const [batchPending, setBatchPending] = useState(false);
  const [dirtyDraftIds, setDirtyDraftIds] = useState<ReadonlySet<string>>(
    () => new Set(),
  );
  const [batchResult, setBatchResult] = useState<BatchIntakeResult | null>(
    null,
  );
  const [defaults, setDefaults] = useState<IntakeSessionDefaults>(
    defaultIntakeSessionDefaults,
  );
  const locations = useLibraryLocations(client, libraryId);
  const finder = useRef<FindBookHandle>(null);
  // Photos wait in memory with their drafts; a reload loses only the photo.
  const [photos, setPhotos] = useState<ReadonlyMap<string, BookPhotos>>(
    () => new Map(),
  );
  const [photoFailures, setPhotoFailures] = useState<ReadonlySet<string>>(
    () => new Set(),
  );
  const keepPhotos = (draftId: string, taken: BookPhotos | null) => {
    setPhotos((current) => {
      const next = new Map(current);
      if (taken === null) next.delete(draftId);
      else next.set(draftId, taken);
      return next;
    });
  };

  const refresh = useCallback(async () => {
    if (store === null) return;
    try {
      setDrafts(await store.listIntakeDrafts(libraryId));
      setStorageError(false);
    } catch {
      setStorageError(true);
    } finally {
      setLoading(false);
    }
  }, [libraryId, store]);

  useEffect(() => {
    if (store === null) return;
    let active = true;
    void store
      .listIntakeDrafts(libraryId)
      .then((listed) => {
        if (active) {
          setDrafts(listed);
          setStorageError(false);
        }
      })
      .catch(() => {
        if (active) setStorageError(true);
      })
      .finally(() => {
        if (active) setLoading(false);
      });
    return () => {
      active = false;
    };
  }, [libraryId, store]);

  const save = async (draft: IntakeDraftV1) => {
    if (store === null) return false;
    try {
      await store.putIntakeDraft(draft);
      await refresh();
      return true;
    } catch (error) {
      // A pause while another tab deletes the partition is not a failure.
      if (!(error instanceof LocalStorePausedError)) setStorageError(true);
      return false;
    }
  };

  const saveWithPhotos = async (draft: IntakeDraftV1, taken: BookPhotos) => {
    if (!(await save(draft))) return false;
    keepPhotos(draft.id, taken);
    return true;
  };

  const savePhotos = async (draft: IntakeDraftV1, catalogEntryId: string) => {
    const taken = photos.get(draft.id);
    if (taken === undefined) return;
    const saved = await saveBookPhotos(
      client,
      libraryId,
      catalogEntryId,
      taken,
    );
    if (!saved) setPhotoFailures((current) => new Set(current).add(draft.id));
    keepPhotos(draft.id, null);
  };

  const remove = async (draft: IntakeDraftV1) => {
    if (store === null) return;
    keepPhotos(draft.id, null);
    try {
      await store.removeIntakeDraft(libraryId, draft.id);
      setDirtyDraftIds((current) => {
        if (!current.has(draft.id)) return current;
        const next = new Set(current);
        next.delete(draft.id);
        return next;
      });
      await refresh();
    } catch (error) {
      if (!(error instanceof LocalStorePausedError)) setStorageError(true);
    }
  };

  // A deleted partition leaves nothing to list.
  const drafts = storeStatus === "erased" ? noDrafts : storedDrafts;
  const readyCount = drafts.filter((draft) => draft.status === "Ready").length;
  const hasUnsavedReviews = dirtyDraftIds.size > 0;
  const setDraftDirty = useCallback((draftId: string, dirty: boolean) => {
    setDirtyDraftIds((current) => {
      if (current.has(draftId) === dirty) return current;
      const next = new Set(current);
      if (dirty) next.add(draftId);
      else next.delete(draftId);
      return next;
    });
  }, []);
  const addAll = async () => {
    setBatchPending(true);
    setBatchResult(null);
    const result = await addAllReadyDrafts(client, drafts, save, savePhotos);
    setBatchResult(result);
    setBatchPending(false);
  };

  const shownMethods = methods.filter((value) => {
    // The catalogue that the libraries of one server share.
    if (value === "shared") return hasServer;
    // When nothing is looked up, the first form is already the one to type in.
    // What was typed in this one before stays in reach.
    return value !== "manual" || canLookUp || method === "manual";
  });
  const libraryLabel = summary.name ?? t("books.title");
  const showMethod = (next: Method) => {
    setMethod(next);
    if (window.location.hash !== "") {
      window.history.replaceState(
        window.history.state,
        "",
        window.location.pathname,
      );
    }
  };

  return (
    <section className="page">
      <PageHeader
        crumbs={[
          { label: t("navigation.libraries"), to: "/libraries" },
          {
            label: libraryLabel,
            to: `/libraries/${libraryId}/books`,
            state: { libraryName: summary.name ?? undefined },
          },
        ]}
        title={t("intake.title")}
        meta={t("intake.description", { library: libraryLabel })}
      />

      {storageError || storeStatus === "error" ? (
        <p role="alert" className="notice notice--error mb-5">
          <span>{t("intake.storageError")}</span>
        </p>
      ) : null}

      {isOffline ? (
        <p role="status" className="notice mb-5">
          <span>{t("intake.offline")}</span>
        </p>
      ) : null}

      <div className="intake">
        <div className="intake__entry">
          {hasServer || lookups !== "undecided" ? null : (
            <LookupChoice choice={lookups} />
          )}
          <div
            className="segmented mb-4"
            role="tablist"
            aria-label={t("intake.methods.label")}
          >
            {shownMethods.map((value) => (
              <button
                key={value}
                id={`intake-tab-${value}`}
                type="button"
                role="tab"
                aria-selected={method === value}
                aria-controls={`intake-panel-${value}`}
                onClick={() => {
                  showMethod(value);
                }}
              >
                <Icon name={methodIcons[value]} size={18} />
                {value === "find" && !canLookUp
                  ? t("intake.methods.findAlone")
                  : t(`intake.methods.${value}`)}
              </button>
            ))}
          </div>
          <div
            id="intake-panel-find"
            role="tabpanel"
            aria-labelledby="intake-tab-find"
            hidden={method !== "find"}
          >
            <FindBookForm
              key={libraryId}
              ref={finder}
              client={client}
              defaults={defaults}
              disabled={store === null}
              canAdd={canAdd}
              canLookUp={canLookUp}
              libraryId={libraryId}
              locations={locations}
              onSave={saveWithPhotos}
            />
          </div>
          <div
            id="intake-panel-isbn"
            role="tabpanel"
            aria-labelledby="intake-tab-isbn"
            hidden={method !== "isbn"}
          >
            <IsbnDraftForm
              key={libraryId}
              client={client}
              defaults={defaults}
              disabled={store === null}
              canLookUp={canLookUp}
              drafts={drafts}
              libraryId={libraryId}
              onManualEntry={(isbn) => {
                finder.current?.startWith(isbn, "hand");
                showMethod("find");
              }}
              onCoverEntry={(isbn) => {
                finder.current?.startWith(isbn, "photo");
                showMethod("find");
              }}
              onSave={save}
            />
          </div>
          <div
            id="intake-panel-manual"
            role="tabpanel"
            aria-labelledby="intake-tab-manual"
            hidden={method !== "manual"}
          >
            <ManualDraftForm
              key={libraryId}
              client={client}
              defaults={defaults}
              disabled={store === null}
              canAdd={canAdd}
              libraryId={libraryId}
              locations={locations}
              onSave={save}
            />
          </div>
          <div
            id="intake-panel-shared"
            role="tabpanel"
            aria-labelledby="intake-tab-shared"
            hidden={method !== "shared"}
          >
            <SharedDraftForm
              client={client}
              defaults={defaults}
              disabled={store === null}
              libraryId={libraryId}
              onSave={save}
            />
          </div>

          <section
            className="panel stack mt-4"
            aria-labelledby="intake-defaults-title"
          >
            <div>
              <h2 id="intake-defaults-title" className="t-h3">
                {t("intake.defaults.title")}
              </h2>
              <p className="field__hint mt-1">
                {t("intake.defaults.description")}
              </p>
            </div>
            <div className="fields fields--2">
              <div className="field">
                <label className="field__label" htmlFor="intake-default-medium">
                  {t("intake.defaults.medium")}
                </label>
                <select
                  id="intake-default-medium"
                  value={defaults.copyMedium}
                  onChange={(event) => {
                    setDefaults((current) => ({
                      ...current,
                      copyMedium: event.target.value as "Physical" | "Digital",
                    }));
                  }}
                  className="input"
                >
                  <option value="Physical">{t("books.media.physical")}</option>
                  <option value="Digital">{t("books.media.digital")}</option>
                </select>
              </div>
              {hasServer ? (
                <div className="field">
                  <label
                    className="field__label"
                    htmlFor="intake-default-visibility"
                  >
                    {t("intake.defaults.visibility")}
                  </label>
                  <select
                    id="intake-default-visibility"
                    value={defaults.hideFromPublic ? "Private" : "Public"}
                    onChange={(event) => {
                      setDefaults((current) => ({
                        ...current,
                        hideFromPublic: event.target.value === "Private",
                      }));
                    }}
                    className="input"
                  >
                    <option value="Public">
                      {t("intake.defaults.public")}
                    </option>
                    <option value="Private">
                      {t("intake.defaults.private")}
                    </option>
                  </select>
                </div>
              ) : null}
            </div>
            <LocationPicker
              idPrefix="intake-default"
              label={t("intake.location.label")}
              value={defaults.locationId ?? ""}
              digital={defaults.copyMedium === "Digital"}
              locations={locations}
              create={{ client, libraryId }}
              onChange={(value) => {
                setDefaults((current) => ({
                  ...current,
                  locationId: value === "" ? null : value,
                }));
              }}
            />
          </section>
          {hasServer || lookups === "undecided" ? null : (
            <LookupChoice choice={lookups} />
          )}
        </div>

        <section className="intake__queue" aria-labelledby="intake-queue-title">
          <div className="section__head">
            <div>
              <h2 id="intake-queue-title" className="t-h2">
                {t("intake.queue.title")}
              </h2>
              <p className="status-text">
                {t("intake.queue.count", { count: drafts.length })}
              </p>
            </div>
            <button
              type="button"
              disabled={
                batchPending ||
                readyCount === 0 ||
                hasUnsavedReviews ||
                store === null ||
                !canAdd
              }
              aria-describedby={
                hasUnsavedReviews ? "intake-unsaved-reviews" : undefined
              }
              onClick={() => void addAll()}
              className="btn btn--primary"
            >
              {batchPending
                ? t("intake.queue.addingAll")
                : t("intake.queue.addAll", { count: readyCount })}
            </button>
          </div>
          {hasUnsavedReviews ? (
            <p
              id="intake-unsaved-reviews"
              role="status"
              className="notice notice--warn mb-3"
            >
              <span>{t("intake.queue.unsavedReviews")}</span>
            </p>
          ) : null}
          <div aria-live="polite" aria-atomic="true">
            {batchResult === null ? null : (
              <p role="status" className="notice notice--success mb-3">
                <span>
                  {t("intake.queue.batchResult", {
                    added: batchResult.added,
                    failed: batchResult.failed,
                  })}
                </span>
              </p>
            )}
          </div>
          {(loading && storeStatus !== "error" && storeStatus !== "erased") ||
          storeStatus === "opening" ? (
            <IntakePending />
          ) : drafts.length === 0 ? (
            <div className="empty">
              <h3 className="t-h3">{t("intake.queue.emptyTitle")}</h3>
              <p>{t("intake.queue.emptyDescription")}</p>
            </div>
          ) : (
            <ol className="stack m-0 p-0">
              {drafts.map((draft) => (
                <li key={draft.id} className="list-none">
                  <DraftReviewCard
                    client={client}
                    draft={draft}
                    disabled={batchPending}
                    locations={locations}
                    photos={photos.get(draft.id) ?? noPhotos}
                    photosFailed={photoFailures.has(draft.id)}
                    onAdded={savePhotos}
                    onPhotos={({ id }, taken) => {
                      keepPhotos(id, taken);
                    }}
                    onRemove={remove}
                    onSave={save}
                    onDirtyChange={setDraftDirty}
                  />
                </li>
              ))}
            </ol>
          )}
        </section>
      </div>
    </section>
  );
}

function readLibraryName(state: unknown): string | undefined {
  return typeof state === "object" &&
    state !== null &&
    "libraryName" in state &&
    typeof state.libraryName === "string"
    ? state.libraryName
    : undefined;
}

function IntakePending() {
  const { t } = useTranslation();
  return (
    <p role="status" className="pending-state">
      {t("intake.loading")}
    </p>
  );
}
