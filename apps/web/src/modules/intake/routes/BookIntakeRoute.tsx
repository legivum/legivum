import { useCallback, useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link, Navigate, useLocation, useParams } from "react-router";

import { useAuth } from "../../identity-access";
import { useLocalDataStore, type IntakeDraftV1 } from "../../../offline";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { DraftReviewCard } from "../components/DraftReviewCard";
import { ManualDraftForm } from "../components/ManualDraftForm";
import { IsbnDraftForm } from "../components/IsbnDraftForm";
import { PhotoOcrDraftForm } from "../components/PhotoOcrDraftForm";
import { SharedDraftForm } from "../components/SharedDraftForm";
import { addAllReadyDrafts, type BatchIntakeResult } from "../batchIntake";
import {
  defaultIntakeSessionDefaults,
  type IntakeSessionDefaults,
} from "../candidateToDraft";
import { LocationPicker } from "../components/LocationPicker";
import { useLibraryLocations } from "../locations/useLibraryLocations";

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
    libraryName?: string;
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
  libraryName?: string;
}>) {
  const { t } = useTranslation();
  const { status: storeStatus, store } = useLocalDataStore();
  const [drafts, setDrafts] = useState<readonly IntakeDraftV1[]>([]);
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
  const [manualSeed, setManualSeed] = useState<
    Readonly<{ isbn: string; requestId: number }> | undefined
  >();
  const [ocrSeed, setOcrSeed] = useState<
    Readonly<{ isbn: string; requestId: number }> | undefined
  >();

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
      .then((storedDrafts) => {
        if (active) {
          setDrafts(storedDrafts);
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
    } catch {
      setStorageError(true);
      return false;
    }
  };

  const remove = async (draft: IntakeDraftV1) => {
    if (store === null) return;
    try {
      await store.removeIntakeDraft(libraryId, draft.id);
      setDirtyDraftIds((current) => {
        if (!current.has(draft.id)) return current;
        const next = new Set(current);
        next.delete(draft.id);
        return next;
      });
      await refresh();
    } catch {
      setStorageError(true);
    }
  };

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
    const result = await addAllReadyDrafts(client, drafts, save);
    setBatchResult(result);
    setBatchPending(false);
  };

  return (
    <section className="mx-auto min-h-[calc(100dvh-5rem)] w-full max-w-7xl px-5 py-8 sm:px-8 sm:py-12 lg:px-12">
      <div className="border-b border-line pb-7">
        <Link
          to={`/libraries/${libraryId}/books`}
          state={{ libraryName }}
          className="inline-flex min-h-11 items-center rounded-full text-sm font-semibold text-brand underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-brand"
        >
          {t("intake.backToBooks")}
        </Link>
        <p className="mt-4 text-sm font-semibold uppercase tracking-eyebrow text-brand">
          {t("intake.eyebrow")}
        </p>
        <h1 className="mt-2 font-display text-4xl font-semibold tracking-tight text-ink sm:text-5xl">
          {t("intake.title")}
        </h1>
        <p className="mt-3 max-w-2xl leading-7 text-muted">
          {t("intake.description", {
            library: libraryName ?? t("books.title"),
          })}
        </p>
      </div>

      <fieldset className="mt-6 rounded-2xl border border-line bg-paper/80 p-5">
        <legend className="px-2 font-display text-xl font-semibold text-ink">
          {t("intake.defaults.title")}
        </legend>
        <p className="text-sm leading-6 text-muted">
          {t("intake.defaults.description")}
        </p>
        <div className="mt-4 grid gap-4 sm:grid-cols-2">
          <label
            className="text-sm font-semibold"
            htmlFor="intake-default-medium"
          >
            {t("intake.defaults.medium")}
            <select
              id="intake-default-medium"
              value={defaults.copyMedium}
              onChange={(event) => {
                setDefaults((current) => ({
                  ...current,
                  copyMedium: event.target.value as "Physical" | "Digital",
                }));
              }}
              className="mt-2 min-h-11 w-full rounded-xl border border-line bg-canvas px-3 text-ink"
            >
              <option value="Physical">{t("books.media.physical")}</option>
              <option value="Digital">{t("books.media.digital")}</option>
            </select>
          </label>
          <label
            className="text-sm font-semibold"
            htmlFor="intake-default-visibility"
          >
            {t("intake.defaults.visibility")}
            <select
              id="intake-default-visibility"
              value={defaults.hideFromPublic ? "Private" : "Public"}
              onChange={(event) => {
                setDefaults((current) => ({
                  ...current,
                  hideFromPublic: event.target.value === "Private",
                }));
              }}
              className="mt-2 min-h-11 w-full rounded-xl border border-line bg-canvas px-3 text-ink"
            >
              <option value="Public">{t("intake.defaults.public")}</option>
              <option value="Private">{t("intake.defaults.private")}</option>
            </select>
          </label>
        </div>
        <div className="mt-4">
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
        </div>
      </fieldset>

      {storageError || storeStatus === "error" ? (
        <p
          role="alert"
          className="mt-6 rounded-xl border border-line bg-paper p-4 text-sm font-semibold text-ink"
        >
          {t("intake.storageError")}
        </p>
      ) : null}

      <div className="mt-8 grid gap-8 lg:grid-cols-[minmax(18rem,24rem)_1fr] lg:items-start">
        <div className="grid gap-5">
          <IsbnDraftForm
            key={libraryId}
            client={client}
            defaults={defaults}
            disabled={store === null}
            drafts={drafts}
            libraryId={libraryId}
            onManualEntry={(isbn) => {
              setManualSeed({ isbn, requestId: Date.now() });
            }}
            onPhotoOcrEntry={(isbn) => {
              setOcrSeed({ isbn, requestId: Date.now() });
            }}
            onSave={save}
          />
          <PhotoOcrDraftForm
            key={`photo-ocr-${String(ocrSeed?.requestId ?? 0)}`}
            defaults={defaults}
            disabled={store === null}
            libraryId={libraryId}
            onSave={save}
            {...(ocrSeed === undefined ? {} : { seed: ocrSeed })}
          />
          <ManualDraftForm
            key={`manual-${String(manualSeed?.requestId ?? 0)}`}
            defaults={defaults}
            disabled={store === null}
            libraryId={libraryId}
            onSave={save}
            {...(manualSeed === undefined ? {} : { seed: manualSeed })}
          />
          <SharedDraftForm
            client={client}
            defaults={defaults}
            disabled={store === null}
            libraryId={libraryId}
            onSave={save}
          />
        </div>
        <div>
          <div className="flex flex-wrap items-end justify-between gap-4">
            <div>
              <h2 className="font-display text-3xl font-semibold text-ink">
                {t("intake.queue.title")}
              </h2>
              <p className="mt-1 text-sm text-muted">
                {t("intake.queue.count", { count: drafts.length })}
              </p>
            </div>
            <button
              type="button"
              disabled={batchPending || readyCount === 0 || hasUnsavedReviews}
              aria-describedby={
                hasUnsavedReviews ? "intake-unsaved-reviews" : undefined
              }
              onClick={() => void addAll()}
              className="min-h-11 rounded-full bg-brand px-5 text-sm font-semibold text-brand-contrast disabled:opacity-60"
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
              className="mt-3 text-sm font-semibold text-ink"
            >
              {t("intake.queue.unsavedReviews")}
            </p>
          ) : null}
          <div aria-live="polite" aria-atomic="true">
            {batchResult === null ? null : (
              <p role="status" className="mt-3 text-sm font-semibold text-ink">
                {t("intake.queue.batchResult", {
                  added: batchResult.added,
                  failed: batchResult.failed,
                })}
              </p>
            )}
          </div>
          {(loading && storeStatus !== "error") || storeStatus === "opening" ? (
            <IntakePending />
          ) : drafts.length === 0 ? (
            <div className="mt-5 rounded-2xl border border-dashed border-line bg-paper/60 p-6">
              <p className="font-semibold text-ink">
                {t("intake.queue.emptyTitle")}
              </p>
              <p className="mt-2 text-sm leading-6 text-muted">
                {t("intake.queue.emptyDescription")}
              </p>
            </div>
          ) : (
            <ol className="mt-5 grid gap-4">
              {drafts.map((draft) => (
                <li key={draft.id}>
                  <DraftReviewCard
                    client={client}
                    draft={draft}
                    disabled={batchPending}
                    locations={locations}
                    onRemove={remove}
                    onSave={save}
                    onDirtyChange={setDraftDirty}
                  />
                </li>
              ))}
            </ol>
          )}
        </div>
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
    <p role="status" className="py-8 text-muted">
      {t("intake.loading")}
    </p>
  );
}
