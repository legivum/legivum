import { useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import type { IntakeDraftV1 } from "../../../offline";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import {
  canonicalizeIsbn,
  lookupIsbn,
  type IsbnIntakeCandidate,
} from "../isbnLookupApi";
import { hasQueuedIsbn } from "../batchIntake";
import { createIsbnCameraScanner } from "../camera/isbnCameraScanner";
import {
  candidateToDraft,
  defaultIntakeSessionDefaults,
  type IntakeSessionDefaults,
} from "../candidateToDraft";
import { createIsbnDetectionQueue } from "../isbnDetectionQueue";

const inputClass =
  "mt-2 min-h-11 w-full rounded-xl border border-line bg-canvas px-3 text-ink shadow-inner focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand";

type LookupState =
  | {
      readonly kind:
        | "idle"
        | "loading"
        | "invalid"
        | "not-found"
        | "unavailable"
        | "network"
        | "queue-full"
        | "queued";
      readonly title?: string;
    }
  | { readonly kind: "found"; readonly candidate: IsbnIntakeCandidate }
  | { readonly kind: "storage"; readonly candidate?: IsbnIntakeCandidate };

type IsbnDraftFormProps = Readonly<{
  client: LegivumApiClient;
  disabled: boolean;
  drafts: readonly IntakeDraftV1[];
  defaults?: IntakeSessionDefaults;
  libraryId: string;
  onSave: (draft: IntakeDraftV1) => Promise<boolean>;
  onManualEntry?: (isbn: string) => void;
  onPhotoOcrEntry?: (isbn: string) => void;
  createCameraScanner?: typeof createIsbnCameraScanner;
}>;

export function IsbnDraftForm(props: IsbnDraftFormProps) {
  return <ScopedIsbnDraftForm key={props.libraryId} {...props} />;
}

function ScopedIsbnDraftForm({
  client,
  createCameraScanner = createIsbnCameraScanner,
  disabled,
  drafts,
  defaults = defaultIntakeSessionDefaults,
  libraryId,
  onManualEntry,
  onPhotoOcrEntry,
  onSave,
}: IsbnDraftFormProps) {
  const { t } = useTranslation();
  const [isbn, setIsbn] = useState("");
  const [state, setState] = useState<LookupState>({ kind: "idle" });
  const [queuePending, setQueuePending] = useState(false);
  const [cameraOpen, setCameraOpen] = useState(false);
  const [cameraDetectionQueue] = useState(() =>
    createIsbnDetectionQueue(undefined, () => {
      setState({ kind: "storage" });
    }),
  );
  const requestVersion = useRef(0);
  const optimisticQueuedIsbns = useRef(new Set<string>());
  const scopeGeneration = useRef(0);

  useEffect(() => {
    scopeGeneration.current += 1;
    return () => {
      scopeGeneration.current += 1;
      requestVersion.current += 1;
    };
  }, []);

  useEffect(() => {
    for (const draft of drafts) {
      if (draft.book.isbn === null) continue;
      const canonical = canonicalizeIsbn(draft.book.isbn);
      if (canonical !== null) optimisticQueuedIsbns.current.delete(canonical);
    }
  }, [drafts]);

  const isDuplicate = (value: string) =>
    optimisticQueuedIsbns.current.has(value) || hasQueuedIsbn(drafts, value);

  const search = async (value: string) => {
    const canonical = canonicalizeIsbn(value);
    if (canonical === null) {
      setState({ kind: "invalid" });
      return;
    }
    const generation = scopeGeneration.current;
    const version = ++requestVersion.current;
    setState({ kind: "loading" });
    const outcome = await lookupIsbn(client, canonical);
    if (
      generation !== scopeGeneration.current ||
      version !== requestVersion.current
    ) {
      return;
    }
    setState(outcome);
  };

  const queue = async (candidate: IsbnIntakeCandidate) => {
    const generation = scopeGeneration.current;
    setQueuePending(true);
    const saved = await saveCandidate(candidate);
    if (generation !== scopeGeneration.current) return;
    if (saved) {
      const canonical = canonicalizeIsbn(candidate.isbn);
      if (canonical !== null) optimisticQueuedIsbns.current.add(canonical);
      setIsbn("");
      setState({ kind: "idle" });
    } else {
      setState({ kind: "storage", candidate });
    }
    setQueuePending(false);
  };

  const saveCandidate = async (candidate: IsbnIntakeCandidate) => {
    try {
      return await onSave(candidateToDraft(candidate, libraryId, defaults));
    } catch {
      return false;
    }
  };

  const processCameraDetection = async (detectedIsbn: string) => {
    const generation = scopeGeneration.current;
    setIsbn(detectedIsbn);
    setState({ kind: "loading" });
    const outcome = await lookupIsbn(client, detectedIsbn);
    if (generation !== scopeGeneration.current) return;
    if (outcome.kind !== "found") {
      setState(outcome);
    } else if (isDuplicate(outcome.candidate.isbn)) {
      setState(outcome);
    } else {
      const saved = await saveCandidate(outcome.candidate);
      if (generation !== scopeGeneration.current) return;
      if (saved) {
        const canonical = canonicalizeIsbn(outcome.candidate.isbn);
        if (canonical !== null) optimisticQueuedIsbns.current.add(canonical);
        setState({ kind: "queued", title: outcome.candidate.title });
      } else {
        setState({ kind: "storage", candidate: outcome.candidate });
      }
    }
  };

  const queueCameraDetection = (detectedIsbn: string) => {
    const result = cameraDetectionQueue.enqueue(
      detectedIsbn,
      processCameraDetection,
    );
    if (result === "full") setState({ kind: "queue-full" });
  };

  const cameraFeedback =
    state.kind === "loading"
      ? t("intake.isbn.loading")
      : state.kind === "queued"
        ? t("intake.isbn.camera.queued", { title: state.title })
        : state.kind === "queue-full"
          ? t("intake.isbn.camera.queueFull")
          : state.kind === "not-found" ||
              state.kind === "unavailable" ||
              state.kind === "network" ||
              state.kind === "storage"
            ? t(messageKey(state.kind))
            : null;

  return (
    <section className="rounded-2xl border border-brand/30 bg-brand-soft/30 p-5 shadow-sm">
      <h2 className="font-display text-2xl font-semibold text-ink">
        {t("intake.isbn.title")}
      </h2>
      <p className="mt-2 text-sm leading-6 text-muted">
        {t("intake.isbn.description")}
      </p>
      <form
        role="search"
        onSubmit={(event) => {
          event.preventDefault();
          void search(isbn);
        }}
        className="mt-4"
      >
        <label
          className="block text-sm font-semibold"
          htmlFor="intake-isbn-lookup"
        >
          {t("intake.isbn.label")}
        </label>
        <input
          id="intake-isbn-lookup"
          value={isbn}
          onChange={(event) => {
            requestVersion.current += 1;
            setIsbn(event.target.value);
            setState({ kind: "idle" });
          }}
          inputMode="numeric"
          autoComplete="off"
          placeholder={t("intake.isbn.placeholder")}
          aria-describedby="intake-isbn-hint"
          className={inputClass}
        />
        <p id="intake-isbn-hint" className="mt-2 text-xs leading-5 text-muted">
          {t("intake.isbn.hint")}
        </p>
        <button
          type="button"
          disabled={disabled}
          onClick={() => {
            setCameraOpen((open) => !open);
          }}
          className="mt-3 inline-flex min-h-11 items-center rounded-full border border-line bg-canvas px-5 text-sm font-semibold text-ink"
        >
          {cameraOpen
            ? t("intake.isbn.camera.close")
            : t("intake.isbn.camera.open")}
        </button>
        {cameraOpen ? (
          <IsbnCameraPanel
            createScanner={createCameraScanner}
            feedback={cameraFeedback}
            onClose={() => {
              setCameraOpen(false);
            }}
            onDetected={(detectedIsbn) => {
              queueCameraDetection(detectedIsbn);
            }}
          />
        ) : null}
        <button
          type="submit"
          disabled={disabled || state.kind === "loading"}
          className="mt-4 inline-flex min-h-11 w-full items-center justify-center rounded-full bg-brand px-6 text-sm font-semibold text-brand-contrast disabled:opacity-70"
        >
          {state.kind === "loading"
            ? t("intake.isbn.searching")
            : t("intake.isbn.search")}
        </button>
      </form>
      <div aria-live="polite" aria-atomic="true" className="mt-4">
        {state.kind === "storage" ? (
          <>
            <p role="alert">{t("intake.isbn.storage")}</p>
            {state.candidate === undefined ? null : (
              <CandidatePreview
                candidate={state.candidate}
                disabled={disabled || queuePending}
                duplicate={hasQueuedIsbn(drafts, state.candidate.isbn)}
                onQueue={() =>
                  state.candidate === undefined
                    ? Promise.resolve()
                    : queue(state.candidate)
                }
              />
            )}
          </>
        ) : state.kind === "found" ? (
          <CandidatePreview
            candidate={state.candidate}
            disabled={disabled || queuePending}
            duplicate={hasQueuedIsbn(drafts, state.candidate.isbn)}
            onQueue={() => queue(state.candidate)}
          />
        ) : state.kind === "queued" ? (
          <p role="status" className="text-sm font-semibold text-ink">
            {t("intake.isbn.camera.queued", { title: state.title })}
          </p>
        ) : state.kind !== "idle" && state.kind !== "loading" ? (
          <>
            <p
              role={state.kind === "invalid" ? "alert" : "status"}
              className="text-sm font-semibold text-ink"
            >
              {t(messageKey(state.kind))}
            </p>
            {state.kind === "not-found" ||
            state.kind === "unavailable" ||
            state.kind === "network" ? (
              <div className="mt-3 flex flex-wrap gap-3">
                {onPhotoOcrEntry === undefined ? null : (
                  <button
                    type="button"
                    onClick={() => {
                      const canonical = canonicalizeIsbn(isbn);
                      if (canonical !== null) onPhotoOcrEntry(canonical);
                    }}
                    className="inline-flex min-h-11 items-center rounded-full bg-brand px-5 text-sm font-semibold text-brand-contrast"
                  >
                    {t("intake.isbn.continueWithPhotos")}
                  </button>
                )}
                {onManualEntry === undefined ? null : (
                  <button
                    type="button"
                    onClick={() => {
                      const canonical = canonicalizeIsbn(isbn);
                      if (canonical !== null) onManualEntry(canonical);
                    }}
                    className="inline-flex min-h-11 items-center rounded-full border border-line bg-canvas px-5 text-sm font-semibold text-ink"
                  >
                    {t("intake.isbn.continueManually")}
                  </button>
                )}
              </div>
            ) : null}
          </>
        ) : state.kind === "loading" ? (
          <p role="status" className="text-sm text-muted">
            {t("intake.isbn.loading")}
          </p>
        ) : null}
      </div>
    </section>
  );
}

function IsbnCameraPanel({
  createScanner,
  feedback,
  onClose,
  onDetected,
}: Readonly<{
  createScanner: typeof createIsbnCameraScanner;
  feedback: string | null;
  onClose: () => void;
  onDetected: (isbn: string) => void;
}>) {
  const { t } = useTranslation();
  const preview = useRef<HTMLVideoElement>(null);
  const onDetectedRef = useRef(onDetected);
  const [state, setState] = useState<
    "starting" | "active" | "unsupported" | "permission-denied" | "unavailable"
  >("starting");
  const [previewMode, setPreviewMode] = useState<"native" | "web">("web");

  useEffect(() => {
    onDetectedRef.current = onDetected;
  }, [onDetected]);

  useEffect(() => {
    const video = preview.current;
    if (video === null) {
      setState("unavailable");
      return;
    }
    let mounted = true;
    let stopSession: (() => void) | null = null;
    const abort = new AbortController();
    void createScanner()
      .start({
        preview: video,
        signal: abort.signal,
        onDetected: (isbn) => {
          if (mounted) onDetectedRef.current(isbn);
        },
        onError: (kind) => {
          if (mounted) setState(kind);
        },
      })
      .then((result) => {
        if (!mounted) {
          if (result.kind === "started") result.stop();
          return;
        }
        if (result.kind === "started") {
          stopSession = result.stop;
          setPreviewMode(result.previewMode ?? "web");
          setState("active");
        } else {
          setState(result.kind);
        }
      });
    return () => {
      mounted = false;
      abort.abort();
      stopSession?.();
    };
  }, [createScanner]);

  const message =
    state === "starting"
      ? t("intake.isbn.camera.starting")
      : state === "active"
        ? t("intake.isbn.camera.active")
        : state === "unsupported"
          ? t("intake.isbn.camera.unsupported")
          : state === "permission-denied"
            ? t("intake.isbn.camera.permissionDenied")
            : t("intake.isbn.camera.unavailable");

  return (
    <div
      className={`barcode-scanner-modal overflow-hidden border border-line text-paper ${
        previewMode === "native"
          ? "fixed inset-0 z-50 flex flex-col justify-end bg-transparent p-5"
          : "mt-3 rounded-xl bg-ink p-3"
      }`}
    >
      <video
        ref={preview}
        muted
        playsInline
        aria-label={t("intake.isbn.camera.preview")}
        className={
          previewMode === "native" ||
          state === "unsupported" ||
          state === "permission-denied" ||
          state === "unavailable"
            ? "hidden"
            : "aspect-[3/4] w-full rounded-lg bg-black object-cover sm:aspect-video"
        }
      />
      <p
        role="status"
        className={
          previewMode === "native"
            ? "rounded-xl bg-black/70 p-4 text-center text-sm font-semibold text-white"
            : "mt-2 text-sm font-semibold"
        }
      >
        {message}
      </p>
      {previewMode === "native" && feedback !== null ? (
        <p className="mt-2 rounded-xl bg-black/70 p-3 text-center text-sm text-white">
          {feedback}
        </p>
      ) : null}
      {previewMode === "native" ? (
        <button
          type="button"
          onClick={onClose}
          className="mt-3 min-h-12 rounded-full bg-paper px-5 text-sm font-semibold text-ink"
        >
          {t("intake.isbn.camera.close")}
        </button>
      ) : null}
    </div>
  );
}

function CandidatePreview({
  candidate,
  disabled,
  duplicate,
  onQueue,
}: Readonly<{
  candidate: IsbnIntakeCandidate;
  disabled: boolean;
  duplicate: boolean;
  onQueue: () => Promise<void>;
}>) {
  const { t } = useTranslation();
  const sourceUrl =
    candidate.sources.find((source) => source.sourceUrl !== null)?.sourceUrl ??
    undefined;
  const details = [
    candidate.authors.join(", "),
    candidate.publisher,
    numberText(candidate.publicationYear),
    candidate.pageCount === null
      ? null
      : t("intake.isbn.pages", { count: candidate.pageCount }),
  ].filter(
    (value): value is string => typeof value === "string" && value.length > 0,
  );
  return (
    <article
      className="rounded-xl border border-line bg-paper p-4"
      aria-label={candidate.title}
    >
      <p className="text-xs font-bold uppercase tracking-eyebrow text-brand">
        {candidate.sharedEditionId === null
          ? t("intake.isbn.catalogSuggestion", { provider: candidate.provider })
          : t("intake.isbn.localCatalog")}
      </p>
      <h3 className="mt-2 font-display text-xl font-semibold text-ink">
        {candidate.title}
      </h3>
      {candidate.subtitle === null ? null : (
        <p className="mt-1 text-sm text-muted">{candidate.subtitle}</p>
      )}
      <p className="mt-2 text-sm leading-6 text-muted">
        {[...details, `ISBN ${candidate.isbn}`].join(" · ")}
      </p>
      {sourceUrl === undefined ? null : (
        <a
          href={sourceUrl}
          target="_blank"
          rel="noreferrer"
          className="mt-2 inline-flex min-h-11 items-center text-sm font-semibold text-brand underline-offset-4 hover:underline"
        >
          {t("intake.isbn.source")}
        </a>
      )}
      <p className="mt-2 text-xs leading-5 text-muted">
        {duplicate ? t("intake.isbn.duplicate") : t("intake.isbn.reviewNotice")}
      </p>
      <button
        type="button"
        disabled={disabled}
        onClick={() => void onQueue()}
        className="mt-3 inline-flex min-h-11 items-center rounded-full bg-brand px-5 text-sm font-semibold text-brand-contrast disabled:opacity-70"
      >
        {duplicate ? t("intake.isbn.addAnotherCopy") : t("intake.isbn.queue")}
      </button>
    </article>
  );
}

function numberText(value: number | string | null): string | null {
  return value === null ? null : String(value);
}

function messageKey(
  kind:
    | "invalid"
    | "not-found"
    | "unavailable"
    | "network"
    | "storage"
    | "queue-full",
):
  | "intake.isbn.invalid"
  | "intake.isbn.not-found"
  | "intake.isbn.unavailable"
  | "intake.isbn.network"
  | "intake.isbn.storage"
  | "intake.isbn.camera.queueFull" {
  switch (kind) {
    case "invalid":
      return "intake.isbn.invalid";
    case "not-found":
      return "intake.isbn.not-found";
    case "unavailable":
      return "intake.isbn.unavailable";
    case "network":
      return "intake.isbn.network";
    case "storage":
      return "intake.isbn.storage";
    case "queue-full":
      return "intake.isbn.camera.queueFull";
  }
}
