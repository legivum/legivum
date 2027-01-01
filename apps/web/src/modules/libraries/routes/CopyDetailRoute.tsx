import {
  useCallback,
  useEffect,
  useRef,
  useState,
  type SyntheticEvent,
} from "react";
import { useTranslation } from "react-i18next";
import { Link, Navigate, useLocation, useParams } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { BookCover } from "../../../shared/ui/BookCover";
import { Menu, MenuItem } from "../../../shared/ui/Menu";
import { Breadcrumbs } from "../../../shared/ui/PageHeader";
import { useToast } from "../../../shared/ui/toastContext";
import { useAuth, useHasServer } from "../../identity-access";
import {
  BookNotes,
  StartReadingActions,
  findReadingOfCopy,
  ToReadButton,
  useReadingStates,
  WorkRating,
} from "../../reading";
import { LoadFailure } from "../../../offline";
import {
  changeLibraryCopyState,
  createLibraryLocation,
  getLibraryCopy,
  listLibraryLocations,
  updateLibraryCopy,
  type BookMetadata,
  type CopyDetail,
  type LibraryLocation,
} from "../api/libraryApi";
import { heightText, seriesText } from "../bookSize";
import { BookCategories } from "../components/BookCategories";
import { BookCoverEditor } from "../components/BookCoverEditor";
import { BookMetadataEditor } from "../components/BookMetadataEditor";
import { CopyFields } from "../components/CopyFields";
import {
  copyBindings,
  copyDetailFields,
  copyDetailValues,
  knownCondition,
  noCopyDetails,
} from "../copyDetails";
import { PrivateBookCover } from "../../media";
import { useLibrarySummary } from "../state/useLibrarySummary";

type ViewState = "loading" | "ready" | "unavailable" | "error";

const inputClass = "input mt-1.5";

export function CopyDetailRoute() {
  const { status, apiClient } = useAuth();
  const { libraryId, copyId } = useParams();
  const location = useLocation();
  const libraryName = readLibraryName(location.state);
  const cameFromList = readCameFromList(location.state);
  const readingId = readReadingId(location.state);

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
      cameFromList={cameFromList}
      readingId={readingId}
      {...(libraryName === undefined ? {} : { libraryName })}
    />
  );
}

export function AuthenticatedCopyDetail({
  client,
  libraryId,
  copyId,
  libraryName,
  cameFromList = false,
  readingId = null,
}: Readonly<{
  client: LegivumApiClient;
  libraryId: string;
  copyId: string;
  /** The page before this one is the library's list. */
  cameFromList?: boolean;
  /** The reading this page was opened from. */
  readingId?: string | null;
  libraryName?: string | undefined;
}>) {
  const { t } = useTranslation();
  const notify = useToast();
  const hasServer = useHasServer();
  const summary = useLibrarySummary(client, libraryId, libraryName);
  const [editingCopy, setEditingCopy] = useState(false);
  const [editor, setEditor] = useState<"cover" | "details" | null>(null);
  const [coverVersion, setCoverVersion] = useState(0);
  const [viewState, setViewState] = useState<ViewState>("loading");
  const [copy, setCopy] = useState<CopyDetail | null>(null);
  const [locations, setLocations] = useState<readonly LibraryLocation[]>([]);
  const [locationId, setLocationId] = useState("");
  const [details, setDetails] = useState(noCopyDetails);
  const [pending, setPending] = useState(false);
  const [message, setMessage] = useState<string | null>(null);

  const applyCopy = useCallback((next: CopyDetail) => {
    setCopy(next);
    setLocationId(next.location?.id ?? "");
    setDetails(copyDetailFields(next));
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
    const values = copyDetailValues(details, copy.format);
    const outcome = await updateLibraryCopy(client, libraryId, copyId, {
      expectedRevision: copy.revision,
      locationId: locationId === "" ? null : locationId,
      ...values,
      // Nothing would keep the binding; empty clears it.
      binding: values.binding ?? "",
    });
    setPending(false);
    if (outcome.kind === "ok") {
      applyCopy(outcome.copy);
      setEditingCopy(false);
      notify(t("copy.saveSuccess"));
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
      notify(
        target === "Archived"
          ? t("copy.archiveSuccess")
          : t("copy.restoreSuccess"),
      );
      return;
    }
    notify(t(copyMutationMessage(outcome.kind)));
    if (outcome.kind === "conflict") void load();
  }

  // Edition facts come with the copy; without them the copy is still usable.
  const metadata: BookMetadata | null = copy?.edition ?? null;
  const [readingVersion, setReadingVersion] = useState(0);
  const ratingRef = useRef<HTMLDivElement>(null);
  const readingStates = useReadingStates(
    client,
    metadata === null ? [] : [metadata.workId],
    readingVersion,
  );
  const readingState =
    metadata === null
      ? null
      : (readingStates.byWorkId.get(metadata.workId) ?? null);

  if (viewState === "loading") return <CopyPending />;
  if (viewState === "unavailable") {
    return <CopyUnavailable />;
  }
  if (viewState === "error" || copy === null) {
    return (
      <CopyFailure
        client={client}
        copyId={copyId}
        onRetry={() => {
          void load();
        }}
        readingId={readingId}
      />
    );
  }

  const authors =
    copy.authors.length > 0
      ? copy.authors.join(", ")
      : t("books.unknownAuthor");
  const name = summary.name ?? undefined;
  return (
    <section className="page page--medium">
      {editor === "cover" ? (
        <BookCoverEditor
          client={client}
          libraryId={libraryId}
          catalogEntryId={copy.catalogEntryId}
          book={{ title: copy.title, author: authors }}
          onClose={() => {
            setEditor(null);
          }}
          onChanged={() => {
            setCoverVersion((version) => version + 1);
            void load();
          }}
        />
      ) : null}
      {editor === "details" ? (
        <BookMetadataEditor
          client={client}
          libraryId={libraryId}
          catalogEntryId={copy.catalogEntryId}
          onClose={() => {
            setEditor(null);
          }}
          onUpdated={async () => {
            await load();
            return true;
          }}
        />
      ) : null}
      <div className="page-head pb-0">
        <Breadcrumbs
          crumbs={[
            { label: t("navigation.libraries"), to: "/libraries" },
            {
              label: name ?? t("books.title"),
              to: `/libraries/${libraryId}/books`,
              state: { libraryName: name },
              back: cameFromList,
            },
          ]}
        />
      </div>
      <div className="book-page">
        <div className="book-page__cover">
          <BookCover
            seed={copy.title}
            design={copy.coverDesign}
            title={copy.title}
            author={authors}
          >
            <PrivateBookCover
              client={client}
              libraryId={libraryId}
              catalogEntryId={copy.catalogEntryId}
              refreshVersion={coverVersion}
              offline={false}
            />
          </BookCover>
        </div>
        <div className="book-page__main">
          <div className="book-page__head">
            <div className="min-w-0">
              <h1 className="t-title serif">{copy.title}</h1>
              {copy.subtitle === null ? null : (
                <p className="book-page__subtitle">{copy.subtitle}</p>
              )}
              <p className="book-page__byline">{authors}</p>
              {metadata === null || metadata.translators.length === 0 ? null : (
                <p className="t-muted m-0">
                  {t("books.translatedBy", {
                    names: metadata.translators.join(", "),
                  })}
                </p>
              )}
            </div>
            {copy.canEdit ? (
              <Menu label={t("copy.actions")}>
                <MenuItem
                  icon="image"
                  onSelect={() => {
                    setEditor("cover");
                  }}
                >
                  {t("books.cover.manage")}
                </MenuItem>
                <MenuItem
                  icon="pencil"
                  onSelect={() => {
                    setEditor("details");
                  }}
                >
                  {t("books.card.edit")}
                </MenuItem>
                <MenuItem
                  icon={copy.state === "Active" ? "archive" : "restore"}
                  disabled={pending}
                  onSelect={() => void changeState()}
                >
                  {copy.state === "Active"
                    ? t("copy.archive")
                    : t("copy.restore")}
                </MenuItem>
              </Menu>
            ) : null}
          </div>
          {copy.state === "Archived" ? (
            <p className="notice notice--warn">
              <span>{t("copy.archived")}</span>
            </p>
          ) : null}
          {metadata === null ? null : (
            <StartReadingActions
              client={client}
              targetKind="LibraryCatalogEntry"
              targetId={copy.catalogEntryId}
              copyId={copy.id}
              readingState={readingState}
              stateLoaded={readingStates.loaded}
              stateAvailable={readingStates.available}
              onCompleted={() => {
                setReadingVersion((version) => version + 1);
                ratingRef.current?.focus();
              }}
            />
          )}
          {metadata === null || !readingStates.available ? null : (
            <WorkRating
              key={metadata.workId}
              sliderRef={ratingRef}
              client={client}
              workId={metadata.workId}
              rating={readingState?.rating ?? null}
              finished={
                readingState?.hasCompleted === true &&
                readingState.currentStatus === null
              }
            />
          )}
          {metadata === null ? null : (
            <ToReadButton
              client={client}
              workId={metadata.workId}
              catalogEntryId={copy.catalogEntryId}
              title={copy.title}
            />
          )}
          {hasServer ? (
            <BookCategories
              key={copy.catalogEntryId}
              client={client}
              libraryId={libraryId}
              catalogEntryId={copy.catalogEntryId}
              title={copy.title}
              canEdit={copy.canEdit}
            />
          ) : null}
          <EditionFacts copy={copy} metadata={metadata} />
        </div>
      </div>

      {metadata === null ? null : (
        <BookNotes
          key={metadata.workId}
          client={client}
          workId={metadata.workId}
          title={copy.title}
          book={{ libraryId, copyId: copy.id }}
        />
      )}

      <section className="section" aria-labelledby="copy-title">
        <div className="section__head">
          <h2 id="copy-title" className="t-h2">
            {t("copy.details")}
          </h2>
          {copy.canEdit && !editingCopy ? (
            <button
              type="button"
              className="btn btn--secondary btn--sm"
              onClick={() => {
                setEditingCopy(true);
              }}
            >
              {t("copy.edit")}
            </button>
          ) : null}
        </div>
        {copy.canEdit && editingCopy ? (
          <div className="panel stack">
            <form
              id="copy-edit-form"
              onSubmit={(event) => {
                void save(event);
              }}
              className="stack"
            >
              <div className="fields fields--2">
                <div className="field">
                  <label className="field__label" htmlFor="copy-location">
                    {t("copy.location")}
                  </label>
                  <select
                    id="copy-location"
                    value={locationId}
                    onChange={(event) => {
                      setLocationId(event.target.value);
                    }}
                    className="input"
                  >
                    <option value="">{t("copy.noLocation")}</option>
                    {locations.map((location) => (
                      <option key={location.id} value={location.id}>
                        {`${"— ".repeat(Number(location.depth))}${location.name}`}
                      </option>
                    ))}
                  </select>
                </div>
              </div>
              <CopyFields
                idPrefix="copy"
                fields={details}
                format={copy.format}
                disabled={pending}
                onChange={(change) => {
                  setDetails((current) => ({ ...current, ...change }));
                }}
              />
            </form>
            <LocationCreator
              client={client}
              libraryId={libraryId}
              locations={locations}
              onCreated={(location) => {
                setLocations((current) => [...current, location]);
                setLocationId(location.id);
              }}
            />
            {message === null ? null : (
              <p role="status" className="status-text">
                {message}
              </p>
            )}
            <div className="row justify-end">
              <button
                type="button"
                className="btn btn--ghost"
                disabled={pending}
                onClick={() => {
                  applyCopy(copy);
                  setMessage(null);
                  setEditingCopy(false);
                }}
              >
                {t("copy.cancel")}
              </button>
              <button
                type="submit"
                form="copy-edit-form"
                disabled={pending}
                className="btn btn--primary"
              >
                {pending ? t("copy.saving") : t("copy.save")}
              </button>
            </div>
          </div>
        ) : (
          <>
            {copy.canEdit ? null : (
              <p className="status-text mb-3">{t("copy.readOnly")}</p>
            )}
            <CopyMetadata copy={copy} />
          </>
        )}
      </section>
    </section>
  );
}

function EditionFacts({
  copy,
  metadata,
}: Readonly<{ copy: CopyDetail; metadata: BookMetadata | null }>) {
  const { t, i18n } = useTranslation();
  const rows: [string, string][] = [
    [
      t("copy.facts.format"),
      copy.format === "Audiobook"
        ? `${t(formatKey(copy.format))}, ${
            copy.medium === "Digital"
              ? t("books.media.digital")
              : t("books.media.physical")
          }`
        : t(formatKey(copy.format)),
    ],
  ];
  const add = (label: string, value: string | number | null | undefined) => {
    if (value !== null && value !== undefined && value !== "") {
      rows.push([label, String(value)]);
    }
  };
  add(t("copy.facts.publisher"), metadata?.publisher);
  add(t("copy.facts.place"), metadata?.publicationPlace);
  add(t("copy.facts.year"), metadata?.publicationYear);
  add(
    t("copy.facts.edition"),
    metadata?.editionStatement ?? metadata?.editionNumber,
  );
  add(
    t("copy.facts.series"),
    seriesText(metadata?.seriesTitle, metadata?.seriesNumber),
  );
  add(t("copy.facts.pages"), metadata?.pageCount);
  if (metadata?.heightMillimetres != null)
    add(
      t("copy.facts.height"),
      `${heightText(metadata.heightMillimetres, i18n.language)} cm`,
    );
  add(t("copy.facts.isbn"), copy.isbn);
  add(t("copy.facts.originalTitle"), metadata?.originalTitle);
  return (
    <dl className="facts">
      {rows.map(([label, value]) => (
        <div key={label} className="contents">
          <dt>{label}</dt>
          <dd>{value}</dd>
        </div>
      ))}
    </dl>
  );
}

function formatKey(format: CopyDetail["format"]): string {
  if (format === "EBook") return "books.formats.ebook";
  if (format === "Audiobook") return "books.formats.audiobook";
  return "books.formats.print";
}

function readCameFromList(state: unknown): boolean {
  return (
    typeof state === "object" &&
    state !== null &&
    "fromList" in state &&
    state.fromList === true
  );
}

function readReadingId(state: unknown): string | null {
  return typeof state === "object" &&
    state !== null &&
    "readingId" in state &&
    typeof state.readingId === "string"
    ? state.readingId
    : null;
}

function readLibraryName(state: unknown): string | undefined {
  if (
    typeof state !== "object" ||
    state === null ||
    !("libraryName" in state) ||
    typeof state.libraryName !== "string"
  ) {
    return undefined;
  }
  return state.libraryName;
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
    <details className="disclosure">
      <summary>{t("copy.addLocation")}</summary>
      <form
        onSubmit={(event) => {
          void submit(event);
        }}
        className="fields fields--2 mt-2 items-end"
      >
        <label className="field__label" htmlFor="location-name">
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
        <label className="field__label" htmlFor="location-parent">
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
          className="btn btn--secondary self-end"
        >
          {pending ? t("copy.creatingLocation") : t("copy.createLocation")}
        </button>
      </form>
      {message === null ? null : (
        <p role="status" className="status-text mt-2">
          {message}
        </p>
      )}
    </details>
  );
}

function CopyMetadata({ copy }: { copy: CopyDetail }) {
  const { t } = useTranslation();
  const binding = copyBindings.find((name) => name === copy.binding);
  const condition = knownCondition(copy.condition ?? "");
  return (
    <dl className="facts">
      <dt>{t("copy.location")}</dt>
      <dd>{copy.location?.name ?? t("copy.noLocation")}</dd>
      {copy.format === "Print" ? (
        <>
          <dt>{t("copy.binding")}</dt>
          <dd>{binding === undefined ? "—" : t(`copy.bindings.${binding}`)}</dd>
        </>
      ) : null}
      <dt>{t("copy.condition")}</dt>
      <dd>
        {condition === null
          ? (copy.condition ?? "—")
          : t(`copy.conditions.${condition}`)}
      </dd>
      <dt>{t("copy.acquiredOn")}</dt>
      <dd>{copy.acquiredOn ?? "—"}</dd>
      <dt>{t("copy.acquisitionSource")}</dt>
      <dd>{copy.acquisitionSource ?? "—"}</dd>
      <dt>{t("copy.note")}</dt>
      <dd className="whitespace-pre-wrap">{copy.note ?? "—"}</dd>
    </dl>
  );
}

function CopyPending() {
  const { t } = useTranslation();
  return (
    <div role="status" className="pending-state">
      {t("copy.loading")}
    </div>
  );
}

/** Without a connection the reading is there although the book is not. */
function CopyFailure({
  client,
  copyId,
  readingId: known,
  onRetry,
}: Readonly<{
  client: LegivumApiClient;
  copyId: string;
  /** The reading this page was opened from. */
  readingId: string | null;
  onRetry: () => void;
}>) {
  const { t } = useTranslation();
  const [found, setFound] = useState<string | null>(null);
  useEffect(() => {
    if (known !== null) return;
    let active = true;
    void findReadingOfCopy(client, copyId).then((reading) => {
      if (active) setFound(reading);
    });
    return () => {
      active = false;
    };
  }, [client, copyId, known]);
  const readingId = known ?? found;
  return (
    <section className="page page--narrow pt-8">
      <LoadFailure heading="h1" title={t("copy.errorTitle")} onRetry={onRetry}>
        {readingId === null ? null : (
          <>
            <p className="mt-3">{t("copy.readingWorks")}</p>
            <Link
              to={`/reading/${readingId}`}
              className="btn btn--secondary mt-3"
            >
              {t("reading.start.open")}
            </Link>
          </>
        )}
      </LoadFailure>
    </section>
  );
}

function CopyUnavailable() {
  const { t } = useTranslation();
  return (
    <section className="page page--narrow pt-8">
      <div role="alert" className="error-state">
        <h1 className="t-h2">{t("copy.unavailableTitle")}</h1>
        <Link to="/libraries" className="btn btn--secondary mt-3">
          {t("navigation.libraries")}
        </Link>
      </div>
    </section>
  );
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
