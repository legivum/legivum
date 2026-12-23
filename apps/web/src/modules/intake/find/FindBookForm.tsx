import { useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import type { IntakeDraftV1 } from "../../../offline";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { Icon } from "../../../shared/ui/Icon";
import type { BookSide } from "../../media";
import type { IntakeSessionDefaults } from "../candidateToDraft";
import { lookupIsbn } from "../isbnLookupApi";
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
import { CoverCamera } from "./CoverCamera";
import { createBookReader, type BookReader } from "./coverText";
import {
  bookFromPage,
  combinePageDetails,
  isEmpty,
  readPageDetails,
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
        | "untitled"
        | "searching"
        | "not-found"
        | "unavailable"
        | "network";
    }
  | { readonly kind: "found"; readonly candidates: readonly BookCandidate[] };

type AddResult = Readonly<{
  title: string;
  kind: "added" | "added-without-cover" | "queued" | "failed";
}>;

// Finds a book from a photo of its cover or from typed words, then adds the
// one the reader picks, with the photo as its cover.
export function FindBookForm({
  client,
  defaults,
  disabled,
  libraryId,
  onManualEntry,
  onSave,
  createReader = createBookReader,
}: Readonly<{
  client: LegivumApiClient;
  defaults: IntakeSessionDefaults;
  disabled: boolean;
  libraryId: string;
  onManualEntry: (title: string, photos: BookPhotos) => void;
  /** Keeps a book for review; its photos stay with it until it is added. */
  onSave: (draft: IntakeDraftV1, photos: BookPhotos) => Promise<boolean>;
  createReader?: () => Promise<BookReader>;
}>) {
  const { t } = useTranslation();
  const [camera, setCamera] = useState<BookSide | null>(null);
  const [photo, setPhoto] = useState<Photo | null>(null);
  const [spine, setSpine] = useState<Photo | null>(null);
  const [keepPhoto, setKeepPhoto] = useState(true);
  const [page, setPage] = useState<PageDetails | null>(null);
  // The edition whose number is on that page, when a catalogue knows it.
  const [exact, setExact] = useState<BookCandidate | null>(null);
  const [pageState, setPageState] = useState<"idle" | "reading" | "unread">(
    "idle",
  );
  const [text, setText] = useState("");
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
  const titleInput = useRef<HTMLInputElement>(null);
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

  const readPhoto = async (blob: Blob) => {
    setCamera(null);
    const signal = startRun();
    if (photo !== null) {
      // Another cover may be another book; its spine and page would be wrong.
      bookNumber.current += 1;
      setSpine(null);
      setPage(null);
      setExact(null);
      setPageState("idle");
    }
    setPhoto({ blob, url: URL.createObjectURL(blob) });
    setKeepPhoto(true);
    setText("");
    setState({ kind: "reading" });
    let words = "";
    try {
      words = await (await openReader()).readCover(blob);
    } catch {
      // Reported below, like a cover without readable text.
    }
    if (signal.aborted) return;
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
    setPageState("idle");
    setText("");
    setState({ kind: "idle" });
  };

  const photos: BookPhotos = {
    front: keepPhoto ? (photo?.blob ?? null) : null,
    spine: spine?.blob ?? null,
  };

  const add = async (candidate: BookCandidate, index: number) => {
    setAddingIndex(index);
    setResult(null);
    const draft = foundBookToDraft(candidate, libraryId, defaults);
    const outcome = await addFoundBook(client, draft, photos);
    if (outcome.kind === "added") {
      reset({
        title: candidate.title,
        kind: outcome.photos ? "added" : "added-without-cover",
      });
    } else {
      const queued = await onSave(outcome.draft, photos);
      const next = { title: candidate.title } as const;
      if (queued) reset({ ...next, kind: "queued" });
      else setResult({ ...next, kind: "failed" });
    }
    setAddingIndex(null);
  };

  const review = async (candidate: BookCandidate, index: number) => {
    setAddingIndex(index);
    const draft = foundBookToDraft(candidate, libraryId, defaults);
    if (await onSave(draft, photos))
      reset({ title: candidate.title, kind: "queued" });
    else setResult({ title: candidate.title, kind: "failed" });
    setAddingIndex(null);
  };

  const describeByHand = async () => {
    const title = text.trim();
    if (page !== null && title === "") {
      // Leaving now would lose what was read from the page.
      setState({ kind: "untitled" });
      titleInput.current?.focus();
      return;
    }
    if (page === null) {
      onManualEntry(title, photos);
      reset(null);
      return;
    }
    // Enough is known for a draft; the queue has every field to correct.
    await review(bookFromPage(title, page), -1);
  };

  const found = state.kind === "found" ? state.candidates : [];
  const candidates = (
    exact === null
      ? found
      : [exact, ...found.filter(({ isbn }) => isbn !== exact.isbn)]
  ).map((candidate) => withPageDetails(candidate, page));

  const busy = state.kind === "reading" || state.kind === "searching";
  const adding = addingIndex !== null;

  return (
    <section className="panel stack">
      <div>
        <h2 className="t-h3 mb-1">{t("intake.find.title")}</h2>
        <p className="field__hint m-0">{t("intake.find.description")}</p>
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
      <form
        role="search"
        className="flex items-end gap-3"
        onSubmit={(event) => {
          event.preventDefault();
          if (text.trim() !== "") void search(text, startRun());
        }}
      >
        {photo === null ? null : (
          <img
            src={photo.url}
            alt={t("intake.find.photoAlt")}
            className="w-16 flex-none rounded-sm shadow-sm"
          />
        )}
        <label className="field min-w-0 flex-1">
          <span className="field__label">{t("intake.find.words")}</span>
          <input
            ref={titleInput}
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
          disabled={disabled || busy || text.trim() === ""}
        >
          {t("intake.find.search")}
        </button>
      </form>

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

      <SpinePart
        photo={spine}
        disabled={disabled || adding}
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
            <span>{t(`intake.find.state.${state.kind}`)}</span>
          </p>
        )}
        {result === null ? null : (
          <p
            role={result.kind === "failed" ? "alert" : "status"}
            className={`notice notice--${
              result.kind === "failed"
                ? "error"
                : result.kind === "added"
                  ? "success"
                  : "warn"
            }`}
          >
            <span>
              {t(`intake.find.result.${result.kind}`, { title: result.title })}
            </span>
          </p>
        )}
      </div>

      {candidates.length > 0 ? (
        <>
          <h3 ref={resultsHeading} className="t-h3 m-0 scroll-mb-60">
            {t("intake.find.which")}
          </h3>
          <ul className="item-list m-0">
            {candidates
              .slice(0, showAll ? undefined : FIRST_CANDIDATES)
              .map((candidate, index) => (
                <li key={candidateKey(candidate, index)}>
                  <FoundBook
                    candidate={candidate}
                    disabled={disabled || adding}
                    adding={addingIndex === index}
                    onAdd={() => void add(candidate, index)}
                    onReview={() => void review(candidate, index)}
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

      {photo !== null ||
      spine !== null ||
      page !== null ||
      (!busy && state.kind !== "idle") ? (
        <button
          type="button"
          className="link self-start"
          disabled={disabled || adding}
          onClick={() => {
            void describeByHand();
          }}
        >
          {t("intake.find.manual")}
        </button>
      ) : null}

      {camera === null ? null : (
        <CoverCamera
          side={camera}
          onCapture={(blob) => {
            if (camera === "front") {
              void readPhoto(blob);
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

function SpinePart({
  photo,
  disabled,
  onOpen,
  onClear,
}: Readonly<{
  photo: Photo | null;
  disabled: boolean;
  onOpen: () => void;
  onClear: () => void;
}>) {
  const { t } = useTranslation();
  return (
    <div className="flex items-center gap-3">
      {photo === null ? null : (
        <img
          src={photo.url}
          alt={t("intake.find.spine.alt")}
          className="h-24 max-w-16 flex-none rounded-sm shadow-sm"
        />
      )}
      <div className="grid gap-1.5">
        <button
          type="button"
          className="btn btn--secondary justify-self-start"
          disabled={disabled}
          onClick={onOpen}
        >
          <Icon name="camera" />
          {t(
            photo === null
              ? "intake.find.spine.add"
              : "intake.find.spine.again",
          )}
        </button>
        {photo === null ? (
          <p className="field__hint m-0">{t("intake.find.spine.hint")}</p>
        ) : (
          <button
            type="button"
            className="link t-small justify-self-start"
            disabled={disabled}
            onClick={onClear}
          >
            {t("intake.find.spine.clear")}
          </button>
        )}
      </div>
    </div>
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
  disabled,
  adding,
  onAdd,
  onReview,
}: Readonly<{
  candidate: BookCandidate;
  disabled: boolean;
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
    candidate.pageCount === null
      ? null
      : t("intake.isbn.pages", { count: Number(candidate.pageCount) }),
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
          {candidate.sharedEditionId === null
            ? candidate.provider
            : t("intake.isbn.localCatalog")}
        </p>
      </div>
      <div className="flex flex-none flex-col items-stretch gap-1">
        <button
          type="button"
          className="btn btn--primary btn--sm"
          disabled={disabled}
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
