import {
  useEffect,
  useImperativeHandle,
  useRef,
  useState,
  type Ref,
} from "react";
import { useTranslation } from "react-i18next";

import type { IntakeDraftV1 } from "../../../offline";
import { useHasServer } from "../../identity-access";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { Icon } from "../../../shared/ui/Icon";
import { CopyFields, copyDetailFields, seriesText } from "../../libraries";
import { CoverCamera, type BookSide } from "../../media";
import type { IntakeSessionDefaults } from "../candidateToDraft";
import { AddResultNotice, type AddResult } from "../components/AddResultNotice";
import { BookDetailsForm } from "../components/BookDetailsForm";
import {
  createReviewedDraft,
  fieldsOf,
  withCopyDetails,
  type IntakeReviewFields,
} from "../intakeDrafts";
import type { LibraryLocationsState } from "../locations/useLibraryLocations";
import { lookupIsbn, sameIsbn, sourceName } from "../isbnLookupApi";
import {
  addFoundBook,
  foundBookToDraft,
  type BookPhotos,
} from "./addFoundBook";
import {
  MAX_SEARCH_TEXT,
  searchBooksByText,
  type BookCandidate,
} from "./bookSearchApi";
import { PhotoPart } from "./PhotoPart";
import { createBookReader, type BookReader } from "./coverText";
import {
  bookFromPage,
  combinePageDetails,
  isEmpty,
  readPageDetails,
  withBarcode,
  withPageDetails,
  type PageDetails,
} from "./pageDetails";

// Printings of one book look alike, so more of them rarely help.
const FIRST_CANDIDATES = 4;

interface Photo {
  readonly blob: Blob;
  readonly url: string;
}

type SearchState =
  | {
      readonly kind:
        | "idle"
        | "reading"
        | "unread"
        | "searching"
        | "not-found"
        | "unavailable"
        | "network";
    }
  | { readonly kind: "found"; readonly candidates: readonly BookCandidate[] };

export interface FindBookHandle {
  /** Goes on with a book whose number no catalogue answered for. */
  readonly startWith: (isbn: string, by: "photo" | "hand") => void;
}

// Finds a book from a photo of its cover or from typed words, then adds the
// one the reader picks, with the photo as its cover. A book that is not listed
// is described in the same place, while it is in hand.
export function FindBookForm({
  client,
  defaults,
  disabled,
  canAdd,
  canLookUp = true,
  libraryId,
  locations,
  onSave,
  createReader = createBookReader,
  ref,
}: Readonly<{
  client: LegivumApiClient;
  defaults: IntakeSessionDefaults;
  /** Nothing can be kept on this device. */
  disabled: boolean;
  /** The server takes books now. */
  canAdd: boolean;
  /** There are catalogues to ask; without them the book is described. */
  canLookUp?: boolean;
  libraryId: string;
  locations: LibraryLocationsState;
  /** Keeps a book for review; its photos stay with it until it is added. */
  onSave: (draft: IntakeDraftV1, photos: BookPhotos) => Promise<boolean>;
  createReader?: () => Promise<BookReader>;
  ref?: Ref<FindBookHandle>;
}>) {
  const { t } = useTranslation();
  const [camera, setCamera] = useState<BookSide | null>(null);
  const [photo, setPhoto] = useState<Photo | null>(null);
  const [spine, setSpine] = useState<Photo | null>(null);
  const [keepPhoto, setKeepPhoto] = useState(true);
  // Scanned from this copy before it was photographed.
  const [barcode, setBarcode] = useState<string | null>(null);
  const [page, setPage] = useState<PageDetails | null>(null);
  // The edition whose number is on that page, when a catalogue knows it.
  const [exact, setExact] = useState<BookCandidate | null>(null);
  const [pageState, setPageState] = useState<"idle" | "reading" | "unread">(
    "idle",
  );
  const [text, setText] = useState("");
  const alone = !useHasServer();
  const [describing, setDescribing] = useState(!canLookUp);
  const [typed, setTyped] = useState<Partial<IntakeReviewFields>>({});
  // Lookups were just switched on or off; what was typed stays in sight.
  const [couldLookUp, setCouldLookUp] = useState(canLookUp);
  if (couldLookUp !== canLookUp) {
    setCouldLookUp(canLookUp);
    setDescribing(!canLookUp || Object.keys(typed).length > 0);
  }
  const [state, setState] = useState<SearchState>({ kind: "idle" });
  const [showAll, setShowAll] = useState(false);
  const [addingIndex, setAddingIndex] = useState<number | null>(null);
  const [result, setResult] = useState<AddResult | null>(null);
  const reader = useRef<Promise<BookReader> | null>(null);
  const running = useRef<AbortController | null>(null);
  // Counts finished books, so a slow page cannot describe the next one.
  const bookNumber = useRef(0);

  useEffect(
    () => () => {
      running.current?.abort();
      void reader.current?.then(
        (opened) => {
          opened.close();
        },
        () => undefined,
      );
      reader.current = null;
    },
    [],
  );
  useEffect(
    () => () => {
      if (photo !== null) URL.revokeObjectURL(photo.url);
    },
    [photo],
  );
  useEffect(
    () => () => {
      if (spine !== null) URL.revokeObjectURL(spine.url);
    },
    [spine],
  );

  // On a phone the results start below the photo and the search box.
  const resultsHeading = useRef<HTMLHeadingElement>(null);
  const resultsShown = state.kind === "found" || exact !== null;
  useEffect(() => {
    if (resultsShown)
      resultsHeading.current?.scrollIntoView({
        behavior: "smooth",
        block: "nearest",
      });
  }, [resultsShown, state]);

  const startRun = (): AbortSignal => {
    running.current?.abort();
    running.current = new AbortController();
    setResult(null);
    return running.current.signal;
  };

  const search = async (query: string, signal: AbortSignal) => {
    setState({ kind: "searching" });
    setShowAll(false);
    const outcome = await searchBooksByText(client, query, signal);
    if (!signal.aborted) setState(outcome);
  };

  // Kept open between books: loading it is slower than reading a photo.
  const openReader = async (): Promise<BookReader> => {
    reader.current ??= createReader();
    try {
      return await reader.current;
    } catch (error) {
      reader.current = null;
      throw error;
    }
  };

  // The page belongs to the book being added, so it joins the search in
  // progress instead of starting a new one.
  const readPage = async (blob: Blob) => {
    setPageState("reading");
    setResult(null);
    const book = bookNumber.current;
    let read: PageDetails | null = null;
    try {
      read = readPageDetails(await (await openReader()).readPage(blob));
    } catch {
      // Reported below, like a page without anything usable on it.
    }
    if (book !== bookNumber.current) return;
    if (read === null || isEmpty(read)) {
      setPageState("unread");
      return;
    }
    setPageState("idle");
    setPage(combinePageDetails(page, read));
    if (read.isbn === null) return;
    const match = await lookupIsbn(client, read.isbn);
    if (book !== bookNumber.current || match.kind !== "found") return;
    const { sources, ...edition } = match.candidate;
    setExact({
      ...edition,
      editionNumber: null,
      editionStatement: null,
      sourceUrl: sources.find(({ sourceUrl }) => sourceUrl)?.sourceUrl ?? null,
    });
  };

  const readPhoto = async (blob: Blob, original: Blob) => {
    setCamera(null);
    const signal = startRun();
    // While its details are typed, a new cover can only be of the same book.
    if (photo !== null && !describing) {
      // Another cover may be another book; its spine and page would be wrong.
      bookNumber.current += 1;
      setSpine(null);
      setPage(null);
      setExact(null);
      setTyped({});
      setPageState("idle");
    }
    setPhoto({ blob, url: URL.createObjectURL(blob) });
    setKeepPhoto(true);
    if (!describing) setText("");
    setState({ kind: "reading" });
    let words = "";
    try {
      words = await (await openReader()).readCover(original);
    } catch {
      // Reported below, like a cover without readable text.
    }
    if (signal.aborted) return;
    if (describing) {
      if (words !== "") setText(words);
      setState({ kind: "idle" });
      return;
    }
    setText(words);
    if (words === "") setState({ kind: "unread" });
    else await search(words, signal);
  };

  const reset = (next: AddResult | null) => {
    running.current?.abort();
    bookNumber.current += 1;
    setCamera(null);
    setResult(next);
    setExact(null);
    setPhoto(null);
    setSpine(null);
    setPage(null);
    setBarcode(null);
    setDescribing(!canLookUp);
    setTyped({});
    setPageState("idle");
    setText("");
    setState({ kind: "idle" });
  };

  // The reader may have gone on to the next book while this one was saved.
  const finish = (book: number, next: AddResult) => {
    if (book === bookNumber.current) reset(next);
    else setResult(next);
  };

  const photos: BookPhotos = {
    front: keepPhoto ? (photo?.blob ?? null) : null,
    spine: spine?.blob ?? null,
  };

  const save = async (
    draft: IntakeDraftV1,
    index: number,
    addNow: boolean,
  ): Promise<void> => {
    const book = bookNumber.current;
    const { title } = draft.book;
    setAddingIndex(index);
    setResult(null);
    const outcome = addNow
      ? await addFoundBook(client, draft, photos)
      : ({ kind: "failed", draft } as const);
    if (outcome.kind === "added")
      finish(book, {
        title,
        kind: outcome.photos ? "added" : "added-without-cover",
      });
    else if (await onSave(outcome.draft, photos))
      finish(book, { title, kind: "queued" });
    else setResult({ title, kind: "failed" });
    setAddingIndex(null);
  };

  // What is known without typing: the words on the cover, the page, the number.
  const described = foundBookToDraft(
    withBarcode(bookFromPage(text.trim(), page), barcode),
    libraryId,
    defaults,
  );
  const fields = { ...fieldsOf(described), ...typed };

  // Photos already taken join the number, unless they are of a book that has
  // another one or is being added right now.
  const startWith = (isbn: string, by: "photo" | "hand") => {
    const known = barcode ?? page?.isbn ?? null;
    const another =
      addingIndex !== null || (known !== null && !sameIsbn(known, isbn));
    if (another) {
      // Details typed for a book are not thrown away with it.
      const unfinished =
        describing && addingIndex === null && Object.keys(typed).length > 0
          ? createReviewedDraft(described, fields)
          : null;
      if (unfinished !== null) void save(unfinished, -1, false);
      reset(null);
    } else setResult(null);
    setBarcode(isbn);
    if (by === "hand") setDescribing(true);
    else if (another || photo === null) setCamera("front");
  };
  useImperativeHandle(ref, () => ({ startWith }));

  const saveCandidate = (
    candidate: BookCandidate,
    index: number,
    addNow: boolean,
  ) =>
    void save(
      withCopyDetails(
        foundBookToDraft(candidate, libraryId, defaults),
        copyDetailFields(typed),
      ),
      index,
      addNow,
    );

  const describe = () => {
    running.current?.abort();
    setState({ kind: "idle" });
    setResult(null);
    setDescribing(true);
  };

  const found = state.kind === "found" ? state.candidates : [];
  const listed =
    exact === null
      ? found
      : [exact, ...found.filter(({ isbn }) => isbn !== exact.isbn)];
  const isThisCopy = ({ isbn }: BookCandidate) => sameIsbn(isbn, barcode);
  const candidates = [
    ...listed.filter(isThisCopy),
    ...listed.filter((record) => !isThisCopy(record)),
  ].map((record) => ({
    record,
    candidate: withPageDetails(withBarcode(record, barcode), page),
  }));

  const unanswered =
    state.kind === "not-found" ||
    state.kind === "unavailable" ||
    state.kind === "network";
  const busy = state.kind === "reading" || state.kind === "searching";
  const adding = addingIndex !== null;

  const cover =
    photo === null ? null : (
      <img
        src={photo.url}
        alt={t("intake.find.photoAlt")}
        className="w-16 flex-none rounded-sm shadow-sm"
      />
    );
  const notListed =
    barcode !== null ||
    photo !== null ||
    spine !== null ||
    page !== null ||
    (!busy && state.kind !== "idle") ? (
      <button
        type="button"
        className={
          alone && unanswered
            ? "btn btn--secondary self-start"
            : "link self-start"
        }
        disabled={disabled || adding}
        onClick={describe}
      >
        {t("intake.find.manual")}
      </button>
    ) : null;
  const underOtherNumbers =
    barcode !== null &&
    candidates.some(
      ({ record }) => record.isbn !== null && !isThisCopy(record),
    );

  return (
    <section className="panel stack">
      <div>
        <h2 className="t-h3 mb-1">{t("intake.find.title")}</h2>
        <p className="field__hint m-0">
          {t(
            canLookUp
              ? "intake.find.description"
              : "intake.find.descriptionAlone",
          )}
        </p>
      </div>
      <button
        type="button"
        className="btn btn--primary"
        disabled={disabled || adding}
        onClick={() => {
          setCamera("front");
        }}
      >
        <Icon name="camera" />
        {t(photo === null ? "intake.find.photograph" : "intake.find.again")}
      </button>
      {barcode === null || describing ? null : (
        <div className="notice">
          <span>
            {t("intake.find.barcode.kept", { isbn: barcode })}{" "}
            <button
              type="button"
              className="link"
              disabled={adding}
              onClick={() => {
                setBarcode(null);
              }}
            >
              {t("intake.find.barcode.clear")}
            </button>
          </span>
        </div>
      )}
      {describing ? (
        cover
      ) : (
        <form
          role="search"
          className="flex items-end gap-3"
          onSubmit={(event) => {
            event.preventDefault();
            if (text.trim() !== "") void search(text, startRun());
          }}
        >
          {cover}
          <label className="field min-w-0 flex-1">
            <span className="field__label">{t("intake.find.words")}</span>
            <input
              type="search"
              className="input"
              value={text}
              maxLength={MAX_SEARCH_TEXT}
              autoComplete="off"
              placeholder={t("intake.find.placeholder")}
              onChange={(event) => {
                setText(event.target.value);
              }}
            />
          </label>
          <button
            type="submit"
            className="btn btn--secondary"
            disabled={!canAdd || busy || text.trim() === ""}
          >
            {t("intake.find.search")}
          </button>
        </form>
      )}

      {photo === null ? null : (
        <label className="flex items-center gap-2 text-sm">
          <input
            type="checkbox"
            className="size-4 accent-brand"
            checked={keepPhoto}
            onChange={(event) => {
              setKeepPhoto(event.target.checked);
            }}
          />
          {t("intake.find.keepPhoto")}
        </label>
      )}

      <PhotoPart
        side="spine"
        photo={spine?.blob ?? null}
        disabled={disabled || adding}
        hint={t("intake.find.spine.hint")}
        onOpen={() => {
          setCamera("spine");
        }}
        onClear={() => {
          setSpine(null);
        }}
      />

      <PagePart
        details={page}
        state={pageState}
        disabled={disabled || adding || state.kind === "reading"}
        onPhoto={(blob) => void readPage(blob)}
        onClear={() => {
          setPage(null);
          setExact(null);
        }}
      />

      <div aria-live="polite">
        {state.kind === "idle" || state.kind === "found" ? null : (
          <p
            role="status"
            className={busy ? "status-text m-0" : "notice notice--warn"}
          >
            <span>
              {alone && unanswered
                ? t(
                    state.kind === "not-found"
                      ? "intake.lookup.notFound"
                      : "intake.lookup.unavailable",
                  )
                : t(`intake.find.state.${state.kind}`)}
            </span>
          </p>
        )}
        {result === null ? null : <AddResultNotice result={result} />}
      </div>

      {describing ? (
        <>
          {canLookUp ? (
            <button
              type="button"
              className="link self-start"
              disabled={adding}
              onClick={() => {
                setDescribing(false);
              }}
            >
              {t("intake.find.back")}
            </button>
          ) : null}
          <BookDetailsForm
            client={client}
            base={described}
            fields={fields}
            idPrefix="intake-found"
            locations={locations}
            preferredMedium={defaults.copyMedium}
            disabled={disabled}
            canAdd={canAdd}
            pending={adding}
            focusTitle={canLookUp || barcode !== null}
            onChange={(change) => {
              setTyped((current) => ({ ...current, ...change }));
            }}
            onAdd={(draft) => void save(draft, -1, true)}
            onQueue={(draft) => void save(draft, -1, false)}
          />
        </>
      ) : (
        <>
          {notListed === null ? null : (
            <details className="disclosure">
              <summary>{t("copy.addDetails")}</summary>
              <div className="stack mt-2">
                <CopyFields
                  idPrefix="intake-copy"
                  fields={copyDetailFields(typed)}
                  format="Print"
                  disabled={disabled || adding}
                  onChange={(change) => {
                    setTyped((current) => ({ ...current, ...change }));
                  }}
                />
              </div>
            </details>
          )}

          {barcode === null ? null : notListed}

          {candidates.length > 0 ? (
            <>
              <h3 ref={resultsHeading} className="t-h3 m-0 scroll-mb-60">
                {t("intake.find.which")}
              </h3>
              {underOtherNumbers ? (
                <p className="field__hint m-0">
                  {t("intake.find.barcode.otherNumbers")}
                </p>
              ) : null}
              <ul className="item-list m-0">
                {candidates
                  .slice(0, showAll ? undefined : FIRST_CANDIDATES)
                  .map(({ record, candidate }, index) => (
                    <li key={candidateKey(record, index)}>
                      <FoundBook
                        candidate={candidate}
                        record={record}
                        barcode={barcode}
                        disabled={disabled || adding}
                        canAdd={canAdd}
                        adding={addingIndex === index}
                        onAdd={() => {
                          saveCandidate(candidate, index, true);
                        }}
                        onReview={() => {
                          saveCandidate(candidate, index, false);
                        }}
                      />
                    </li>
                  ))}
              </ul>
              {showAll || candidates.length <= FIRST_CANDIDATES ? null : (
                <button
                  type="button"
                  className="btn btn--ghost btn--sm self-start"
                  onClick={() => {
                    setShowAll(true);
                  }}
                >
                  {t("intake.find.more", {
                    count: candidates.length - FIRST_CANDIDATES,
                  })}
                </button>
              )}
            </>
          ) : null}

          {barcode === null ? notListed : null}
        </>
      )}

      {camera === null ? null : (
        <CoverCamera
          side={camera}
          onCapture={(blob, original) => {
            if (camera === "front") {
              void readPhoto(blob, original);
              return;
            }
            setCamera(null);
            setSpine({ blob, url: URL.createObjectURL(blob) });
          }}
          onClose={() => {
            setCamera(null);
          }}
        />
      )}
    </section>
  );
}

function PagePart({
  details,
  state,
  disabled,
  onPhoto,
  onClear,
}: Readonly<{
  details: PageDetails | null;
  state: "idle" | "reading" | "unread";
  disabled: boolean;
  onPhoto: (photo: Blob) => void;
  onClear: () => void;
}>) {
  const { t } = useTranslation();
  const read =
    details === null
      ? []
      : [
          details.editionStatement,
          details.publicationYear?.toString(),
          details.publisher,
          details.publicationPlace,
          details.pageCount === null
            ? null
            : t("intake.isbn.pages", { count: details.pageCount }),
          details.translators.length === 0
            ? null
            : t("intake.find.translatedBy", {
                names: details.translators.join(", "),
              }),
          details.isbn === null ? null : `ISBN ${details.isbn}`,
        ].filter((value) => value != null);
  return (
    <div className="grid gap-1.5">
      <label
        className={`btn btn--secondary justify-self-start${disabled || state === "reading" ? " pointer-events-none opacity-60" : ""}`}
      >
        <Icon name="book" />
        {t(details === null ? "intake.find.page.add" : "intake.find.page.more")}
        {/* The phone's own camera app gives the small print enough detail. */}
        <input
          type="file"
          accept="image/*"
          capture="environment"
          className="sr-only"
          disabled={disabled || state === "reading"}
          onChange={(event) => {
            const file = event.target.files?.[0];
            event.target.value = "";
            if (file !== undefined) onPhoto(file);
          }}
        />
      </label>
      <p className="field__hint m-0" role="status">
        {state === "reading"
          ? t("intake.find.page.reading")
          : state === "unread"
            ? t("intake.find.page.unread")
            : read.length === 0
              ? t("intake.find.page.hint")
              : t("intake.find.page.read", { details: read.join(" · ") })}
      </p>
      {read.length === 0 ? null : (
        <button
          type="button"
          className="link t-small justify-self-start"
          onClick={onClear}
        >
          {t("intake.find.page.clear")}
        </button>
      )}
    </div>
  );
}

function candidateKey(candidate: BookCandidate, index: number): string {
  return candidate.isbn ?? `${candidate.title}-${String(index)}`;
}

function FoundBook({
  candidate,
  record,
  barcode,
  disabled,
  canAdd,
  adding,
  onAdd,
  onReview,
}: Readonly<{
  /** What will be saved. */
  candidate: BookCandidate;
  /** What the catalogue says. */
  record: BookCandidate;
  barcode: string | null;
  disabled: boolean;
  canAdd: boolean;
  adding: boolean;
  onAdd: () => void;
  onReview: () => void;
}>) {
  const { t } = useTranslation();
  const details = [
    candidate.publisher,
    candidate.publicationPlace,
    candidate.publicationYear?.toString(),
    candidate.editionStatement,
    seriesText(candidate.seriesTitle, candidate.seriesNumber),
    candidate.pageCount === null
      ? null
      : t("intake.isbn.pages", { count: Number(candidate.pageCount) }),
    barcode !== null && sameIsbn(record.isbn, barcode)
      ? `ISBN ${barcode}`
      : null,
  ].filter((value) => value != null && value !== "");
  return (
    <article
      className="flex items-start justify-between gap-3 py-3"
      aria-label={candidate.title}
    >
      <div className="min-w-0">
        <p className="serif m-0 font-semibold">{candidate.title}</p>
        <p className="item-row__meta m-0">
          {candidate.authors.join(", ")}
          {candidate.translators.length === 0
            ? null
            : ` · ${t("intake.find.translatedBy", {
                names: candidate.translators.join(", "),
              })}`}
        </p>
        <p className="item-row__meta m-0">{details.join(" · ")}</p>
        <p className="item-row__meta m-0">
          {record.sharedEditionId !== null ? (
            t("intake.isbn.localCatalog")
          ) : record.provider === "OpenLibrary" && record.sourceUrl !== null ? (
            <a
              href={record.sourceUrl}
              target="_blank"
              rel="noreferrer"
              className="link"
            >
              {sourceName(record.provider)}
            </a>
          ) : (
            sourceName(record.provider)
          )}
        </p>
      </div>
      <div className="flex flex-none flex-col items-stretch gap-1">
        <button
          type="button"
          className="btn btn--primary btn--sm"
          disabled={disabled || !canAdd}
          aria-busy={adding}
          onClick={onAdd}
        >
          {t(adding ? "intake.find.adding" : "intake.find.add")}
        </button>
        <button
          type="button"
          className="btn btn--ghost btn--sm"
          disabled={disabled}
          onClick={onReview}
        >
          {t("intake.find.review")}
        </button>
      </div>
    </article>
  );
}
