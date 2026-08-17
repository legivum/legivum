import { useCallback, useEffect, useState, type SyntheticEvent } from "react";
import { useTranslation } from "react-i18next";
import { Link, Navigate, useParams } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { useAuth } from "../../identity-access";
import {
  changeLibraryCopyState,
  createLibraryLocation,
  getLibraryCopy,
  listLibraryLocations,
  updateLibraryCopy,
  type CopyDetail,
  type LibraryLocation,
} from "../api/libraryApi";

type ViewState = "loading" | "ready" | "unavailable" | "error";

const inputClass =
  "mt-2 min-h-11 w-full rounded-xl border border-line bg-canvas px-3 text-ink shadow-inner focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand disabled:opacity-60";

export function CopyDetailRoute() {
  const { status, apiClient } = useAuth();
  const { libraryId, copyId } = useParams();

  if (status === "loading") return <CopyPending />;
  if (status === "setup-required") return <Navigate to="/setup" replace />;
  if (status === "unauthenticated") return <Navigate to="/login" replace />;
  if (status === "error" || libraryId === undefined || copyId === undefined) {
    return <Navigate to="/libraries" replace />;
  }
  return (
    <AuthenticatedCopyDetail
      client={apiClient}
      libraryId={libraryId}
      copyId={copyId}
    />
  );
}

export function AuthenticatedCopyDetail({
  client,
  libraryId,
  copyId,
}: Readonly<{
  client: LegivumApiClient;
  libraryId: string;
  copyId: string;
}>) {
  const { t } = useTranslation();
  const [viewState, setViewState] = useState<ViewState>("loading");
  const [copy, setCopy] = useState<CopyDetail | null>(null);
  const [locations, setLocations] = useState<readonly LibraryLocation[]>([]);
  const [locationId, setLocationId] = useState("");
  const [condition, setCondition] = useState("");
  const [acquiredOn, setAcquiredOn] = useState("");
  const [acquisitionSource, setAcquisitionSource] = useState("");
  const [note, setNote] = useState("");
  const [pending, setPending] = useState(false);
  const [message, setMessage] = useState<string | null>(null);

  const applyCopy = useCallback((next: CopyDetail) => {
    setCopy(next);
    setLocationId(next.location?.id ?? "");
    setCondition(next.condition ?? "");
    setAcquiredOn(next.acquiredOn ?? "");
    setAcquisitionSource(next.acquisitionSource ?? "");
    setNote(next.note ?? "");
  }, []);

  const load = useCallback(async () => {
    setViewState("loading");
    setMessage(null);
    const [copyOutcome, locationOutcome] = await Promise.all([
      getLibraryCopy(client, libraryId, copyId),
      listLibraryLocations(client, libraryId),
    ]);
    if (
      copyOutcome.kind === "not-found" ||
      locationOutcome.kind === "not-found"
    ) {
      setViewState("unavailable");
      return;
    }
    if (copyOutcome.kind !== "ok" || locationOutcome.kind !== "ok") {
      setViewState("error");
      return;
    }
    applyCopy(copyOutcome.copy);
    setLocations(locationOutcome.items);
    setViewState("ready");
  }, [applyCopy, client, copyId, libraryId]);

  useEffect(() => {
    queueMicrotask(() => void load());
  }, [load]);

  async function save(event: SyntheticEvent<HTMLFormElement>) {
    event.preventDefault();
    if (copy === null) return;
    setPending(true);
    setMessage(null);
    const outcome = await updateLibraryCopy(client, libraryId, copyId, {
      expectedRevision: copy.revision,
      locationId: locationId === "" ? null : locationId,
      condition: emptyAsNull(condition),
      acquiredOn: acquiredOn === "" ? null : acquiredOn,
      acquisitionSource: emptyAsNull(acquisitionSource),
      note: note === "" ? null : note,
    });
    setPending(false);
    if (outcome.kind === "ok") {
      applyCopy(outcome.copy);
      setMessage(t("copy.saveSuccess"));
      return;
    }
    setMessage(t(copyMutationMessage(outcome.kind)));
    if (outcome.kind === "conflict") void load();
  }

  async function changeState() {
    if (copy === null) return;
    setPending(true);
    setMessage(null);
    const target = copy.state === "Active" ? "Archived" : "Active";
    const outcome = await changeLibraryCopyState(
      client,
      libraryId,
      copyId,
      target,
      copy.revision,
    );
    setPending(false);
    if (outcome.kind === "ok") {
      applyCopy(outcome.copy);
      setMessage(
        target === "Archived"
          ? t("copy.archiveSuccess")
          : t("copy.restoreSuccess"),
      );
      return;
    }
    setMessage(t(copyMutationMessage(outcome.kind)));
    if (outcome.kind === "conflict") void load();
  }

  if (viewState === "loading") return <CopyPending />;
  if (viewState === "unavailable") {
    return <CopyStatus title={t("copy.unavailableTitle")} onRetry={null} />;
  }
  if (viewState === "error" || copy === null) {
    return (
      <CopyStatus
        title={t("copy.errorTitle")}
        onRetry={() => {
          void load();
        }}
      />
    );
  }

  const contributors =
    copy.authors.length > 0
      ? copy.authors.join(", ")
      : t("books.unknownAuthor");
  return (
    <section className="mx-auto min-h-[calc(100dvh-5rem)] w-full max-w-6xl px-5 py-8 sm:px-8 sm:py-12 lg:px-12">
      <Link
        to={`/libraries/${libraryId}/books`}
        className="inline-flex min-h-11 items-center text-sm font-semibold text-brand underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-brand"
      >
        {t("copy.back")}
      </Link>
      <div className="mt-5 grid gap-8 lg:grid-cols-[minmax(12rem,17rem)_1fr]">
        <aside>
          <div className="relative aspect-[2/3] overflow-hidden rounded-r-2xl rounded-l-sm border border-line bg-brand-soft shadow-lg">
            <span className="absolute inset-y-0 left-0 w-3 border-r border-line/70 bg-ink/5" />
            <div className="relative flex h-full flex-col justify-center p-7 text-center">
              <p className="text-xs font-bold uppercase tracking-eyebrow text-muted">
                {copy.format}
              </p>
              <h1 className="mt-5 [overflow-wrap:anywhere] font-display text-3xl font-semibold leading-tight text-ink">
                {copy.title}
              </h1>
              <p className="mt-5 text-sm font-semibold text-ink">
                {contributors}
              </p>
            </div>
          </div>
          <span className="mt-4 inline-flex rounded-full border border-line bg-paper px-3 py-1 text-xs font-bold text-muted">
            {copy.state === "Archived" ? t("copy.archived") : t("copy.active")}
          </span>
        </aside>

        <div className="min-w-0">
          <p className="text-sm font-semibold uppercase tracking-eyebrow text-brand">
            {t("copy.eyebrow")}
          </p>
          <h2 className="mt-2 font-display text-4xl font-semibold text-ink">
            {t("copy.details")}
          </h2>
          {copy.canEdit ? (
            <form
              onSubmit={(event) => {
                void save(event);
              }}
              className="mt-7 rounded-2xl border border-line bg-paper/80 p-5 shadow-sm sm:p-7"
            >
              <div className="grid gap-5 sm:grid-cols-2">
                <label
                  className="text-sm font-semibold"
                  htmlFor="copy-location"
                >
                  {t("copy.location")}
                  <select
                    id="copy-location"
                    value={locationId}
                    onChange={(event) => {
                      setLocationId(event.target.value);
                    }}
                    className={inputClass}
                  >
                    <option value="">{t("copy.noLocation")}</option>
                    {locations.map((location) => (
                      <option key={location.id} value={location.id}>
                        {`${"— ".repeat(Number(location.depth))}${location.name}`}
                      </option>
                    ))}
                  </select>
                </label>
                <label
                  className="text-sm font-semibold"
                  htmlFor="copy-condition"
                >
                  {t("copy.condition")}
                  <input
                    id="copy-condition"
                    value={condition}
                    onChange={(event) => {
                      setCondition(event.target.value);
                    }}
                    maxLength={80}
                    className={inputClass}
                  />
                </label>
                <label
                  className="text-sm font-semibold"
                  htmlFor="copy-acquired-on"
                >
                  {t("copy.acquiredOn")}
                  <input
                    id="copy-acquired-on"
                    type="date"
                    value={acquiredOn}
                    onChange={(event) => {
                      setAcquiredOn(event.target.value);
                    }}
                    className={inputClass}
                  />
                </label>
                <label className="text-sm font-semibold" htmlFor="copy-source">
                  {t("copy.acquisitionSource")}
                  <input
                    id="copy-source"
                    value={acquisitionSource}
                    onChange={(event) => {
                      setAcquisitionSource(event.target.value);
                    }}
                    maxLength={300}
                    className={inputClass}
                  />
                </label>
              </div>
              <label
                className="mt-5 block text-sm font-semibold"
                htmlFor="copy-note"
              >
                {t("copy.note")}
                <textarea
                  id="copy-note"
                  value={note}
                  onChange={(event) => {
                    setNote(event.target.value);
                  }}
                  maxLength={5000}
                  rows={5}
                  className={`${inputClass} py-3`}
                />
              </label>
              <div className="mt-6 flex flex-wrap gap-3">
                <button
                  type="submit"
                  disabled={pending}
                  className="min-h-11 rounded-full bg-brand px-6 text-sm font-semibold text-brand-contrast disabled:opacity-60"
                >
                  {pending ? t("copy.saving") : t("copy.save")}
                </button>
                <button
                  type="button"
                  disabled={pending}
                  onClick={() => void changeState()}
                  className="min-h-11 rounded-full border border-line bg-canvas px-6 text-sm font-semibold text-ink disabled:opacity-60"
                >
                  {copy.state === "Active"
                    ? t("copy.archive")
                    : t("copy.restore")}
                </button>
              </div>
            </form>
          ) : (
            <div className="mt-7 rounded-2xl border border-line bg-paper p-6">
              <p className="font-semibold text-ink">{t("copy.readOnly")}</p>
              <CopyMetadata copy={copy} />
            </div>
          )}

          {copy.canEdit ? (
            <LocationCreator
              client={client}
              libraryId={libraryId}
              locations={locations}
              onCreated={(location) => {
                setLocations((current) => [...current, location]);
                setLocationId(location.id);
              }}
            />
          ) : null}
          {message === null ? null : (
            <p
              role="status"
              className="mt-5 rounded-xl border border-line bg-paper px-4 py-3 text-sm font-semibold text-ink"
            >
              {message}
            </p>
          )}
        </div>
      </div>
    </section>
  );
}

function LocationCreator({
  client,
  libraryId,
  locations,
  onCreated,
}: Readonly<{
  client: LegivumApiClient;
  libraryId: string;
  locations: readonly LibraryLocation[];
  onCreated: (location: LibraryLocation) => void;
}>) {
  const { t } = useTranslation();
  const [name, setName] = useState("");
  const [parentLocationId, setParentLocationId] = useState("");
  const [pending, setPending] = useState(false);
  const [message, setMessage] = useState<string | null>(null);

  async function submit(event: SyntheticEvent<HTMLFormElement>) {
    event.preventDefault();
    const canonicalName = name.trim();
    if (canonicalName.length === 0) {
      setMessage(t("copy.locationInvalid"));
      return;
    }
    setPending(true);
    const outcome = await createLibraryLocation(client, libraryId, {
      name: canonicalName,
      parentLocationId: parentLocationId === "" ? null : parentLocationId,
      sortOrder: 0,
    });
    setPending(false);
    if (outcome.kind === "ok") {
      onCreated(outcome.location);
      setName("");
      setMessage(t("copy.locationCreated"));
      return;
    }
    setMessage(t("copy.locationError"));
  }

  return (
    <details className="mt-6 rounded-2xl border border-line bg-paper/70 p-5">
      <summary className="min-h-11 cursor-pointer content-center font-semibold text-brand">
        {t("copy.addLocation")}
      </summary>
      <form
        onSubmit={(event) => {
          void submit(event);
        }}
        className="mt-4 grid gap-4 sm:grid-cols-2"
      >
        <label className="text-sm font-semibold" htmlFor="location-name">
          {t("copy.locationName")}
          <input
            id="location-name"
            value={name}
            onChange={(event) => {
              setName(event.target.value);
            }}
            maxLength={120}
            className={inputClass}
          />
        </label>
        <label className="text-sm font-semibold" htmlFor="location-parent">
          {t("copy.parentLocation")}
          <select
            id="location-parent"
            value={parentLocationId}
            onChange={(event) => {
              setParentLocationId(event.target.value);
            }}
            className={inputClass}
          >
            <option value="">{t("copy.noParent")}</option>
            {locations
              .filter((location) => Number(location.depth) < 16)
              .map((location) => (
                <option key={location.id} value={location.id}>
                  {location.name}
                </option>
              ))}
          </select>
        </label>
        <button
          type="submit"
          disabled={pending}
          className="min-h-11 rounded-full bg-brand px-6 text-sm font-semibold text-brand-contrast disabled:opacity-60 sm:col-span-2 sm:justify-self-start"
        >
          {pending ? t("copy.creatingLocation") : t("copy.createLocation")}
        </button>
      </form>
      {message === null ? null : (
        <p role="status" className="mt-3 text-sm text-muted">
          {message}
        </p>
      )}
    </details>
  );
}

function CopyMetadata({ copy }: { copy: CopyDetail }) {
  const { t } = useTranslation();
  return (
    <dl className="mt-5 grid gap-4 sm:grid-cols-2">
      <div>
        <dt className="text-xs font-bold uppercase text-muted">
          {t("copy.location")}
        </dt>
        <dd className="mt-1">{copy.location?.name ?? t("copy.noLocation")}</dd>
      </div>
      <div>
        <dt className="text-xs font-bold uppercase text-muted">
          {t("copy.condition")}
        </dt>
        <dd className="mt-1">{copy.condition ?? "—"}</dd>
      </div>
      <div>
        <dt className="text-xs font-bold uppercase text-muted">
          {t("copy.acquiredOn")}
        </dt>
        <dd className="mt-1">{copy.acquiredOn ?? "—"}</dd>
      </div>
      <div>
        <dt className="text-xs font-bold uppercase text-muted">
          {t("copy.acquisitionSource")}
        </dt>
        <dd className="mt-1">{copy.acquisitionSource ?? "—"}</dd>
      </div>
      <div className="sm:col-span-2">
        <dt className="text-xs font-bold uppercase text-muted">
          {t("copy.note")}
        </dt>
        <dd className="mt-1 whitespace-pre-wrap">{copy.note ?? "—"}</dd>
      </div>
    </dl>
  );
}

function CopyPending() {
  const { t } = useTranslation();
  return (
    <div
      role="status"
      className="mx-auto grid min-h-72 max-w-5xl place-items-center p-8 text-muted"
    >
      {t("copy.loading")}
    </div>
  );
}

function CopyStatus({
  title,
  onRetry,
}: {
  title: string;
  onRetry: (() => void) | null;
}) {
  const { t } = useTranslation();
  return (
    <div
      role="alert"
      className="mx-auto mt-12 max-w-xl rounded-2xl border border-line bg-paper p-8 text-center"
    >
      <h1 className="font-display text-3xl font-semibold">{title}</h1>
      {onRetry === null ? null : (
        <button
          type="button"
          onClick={onRetry}
          className="mt-6 min-h-11 rounded-full bg-brand px-6 font-semibold text-brand-contrast"
        >
          {t("copy.retry")}
        </button>
      )}
    </div>
  );
}

function emptyAsNull(value: string): string | null {
  const trimmed = value.trim();
  return trimmed === "" ? null : trimmed;
}

function copyMutationMessage(
  kind: Exclude<Awaited<ReturnType<typeof updateLibraryCopy>>["kind"], "ok">,
) {
  if (kind === "conflict") return "copy.conflict";
  if (kind === "forbidden") return "copy.forbidden";
  if (kind === "not-found") return "copy.unavailableTitle";
  if (kind === "invalid") return "copy.invalid";
  return "copy.error";
}
