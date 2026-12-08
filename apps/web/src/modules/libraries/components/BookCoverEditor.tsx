import { useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { BookCover } from "../../../shared/ui/BookCover";
import {
  clothCount,
  coverStyles,
  formatCoverDesign,
  parseCoverDesign,
  seedColor,
  type CoverDesign,
} from "../../../shared/ui/bookCloth";
import { Dialog } from "../../../shared/ui/Dialog";
import {
  deleteBookCover,
  getBookCover,
  putBookCover,
  setBookCoverDesign,
  type BookCoverFailure,
  type BookCoverMetadata,
} from "../api/bookCoverApi";
import {
  initialCrop,
  loadCropImage,
  renderCrop,
  type Crop,
  type CropImage,
} from "./coverCrop";
import { CoverCropper } from "./CoverCropper";

type BookCoverEditorProps = Readonly<{
  client: LegivumApiClient;
  libraryId: string;
  catalogEntryId: string;
  book: Readonly<{ title: string; author?: string | undefined }>;
  onClose: () => void;
  onChanged: () => void;
}>;

// Photos larger than this are refused before decoding; the saved cover is a
// 1000 × 1500 JPEG drawn on the device.
const maximumPhotoBytes = 40 * 1024 * 1024;

type ChangeKind = "design" | "photo" | "remove";

export function BookCoverEditor(props: BookCoverEditorProps) {
  const [scope, setScope] = useState({
    client: props.client,
    libraryId: props.libraryId,
    catalogEntryId: props.catalogEntryId,
    generation: 0,
  });
  if (
    scope.client !== props.client ||
    scope.libraryId !== props.libraryId ||
    scope.catalogEntryId !== props.catalogEntryId
  ) {
    setScope({
      client: props.client,
      libraryId: props.libraryId,
      catalogEntryId: props.catalogEntryId,
      generation: scope.generation + 1,
    });
  }
  return <BookCoverEditorSession key={scope.generation} {...props} />;
}

function BookCoverEditorSession({
  client,
  libraryId,
  catalogEntryId,
  book,
  onClose,
  onChanged,
}: BookCoverEditorProps) {
  const { t } = useTranslation();
  const fileInput = useRef<HTMLInputElement>(null);
  // One idempotency key per kind of change: a retry of the same change reuses
  // it, and any edit to that draft starts a new one.
  const operationKeys = useRef(new Map<ChangeKind, string>());
  const lifetime = useRef<AbortController | null>(null);
  const [metadata, setMetadata] = useState<BookCoverMetadata | null>(null);
  const [state, setState] = useState<"loading" | "ready" | "error">("loading");
  const [tab, setTab] = useState<"design" | "photo">("design");
  const [design, setDesign] = useState<CoverDesign | null>(null);
  const [image, setImage] = useState<CropImage | null>(null);
  const [crop, setCrop] = useState<Crop>(initialCrop);
  const [pending, setPending] = useState(false);
  const [message, setMessage] = useState<string | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    lifetime.current = controller;
    void getBookCover(
      client,
      libraryId,
      catalogEntryId,
      controller.signal,
    ).then((outcome) => {
      if (controller.signal.aborted) return;
      if (outcome.kind === "ok") {
        setMetadata(outcome.metadata);
        setTab(outcome.metadata.present ? "photo" : "design");
        setState("ready");
      } else {
        setState("error");
      }
    });
    return () => {
      controller.abort();
    };
  }, [catalogEntryId, client, libraryId]);

  useEffect(
    () => () => {
      if (image !== null) URL.revokeObjectURL(image.url);
    },
    [image],
  );

  const chosen: CoverDesign = design ??
    parseCoverDesign(metadata?.design) ?? {
      style: "classic",
      color: seedColor(book.title),
    };

  const operationKey = (kind: ChangeKind): string => {
    const existing = operationKeys.current.get(kind);
    if (existing !== undefined) return existing;
    const created = crypto.randomUUID();
    operationKeys.current.set(kind, created);
    return created;
  };

  const startDraft = (kind: ChangeKind) => {
    operationKeys.current.delete(kind);
  };

  const run = async (
    kind: ChangeKind,
    mutate: (
      revision: number | string,
      key: string,
      signal: AbortSignal,
    ) => Promise<"ok" | BookCoverFailure>,
    success: string,
  ): Promise<"ok" | BookCoverFailure | null> => {
    const signal = lifetime.current?.signal;
    if (metadata === null || pending || signal === undefined) return null;
    const cancelled = () => signal.aborted;
    setPending(true);
    setMessage(null);
    const outcome = await mutate(metadata.revision, operationKey(kind), signal);
    if (cancelled()) return null;
    if (outcome === "ok" || outcome === "conflict") {
      operationKeys.current.delete(kind);
      const fresh = await getBookCover(
        client,
        libraryId,
        catalogEntryId,
        signal,
      );
      if (cancelled()) return null;
      if (fresh.kind === "ok") setMetadata(fresh.metadata);
      if (outcome === "ok") onChanged();
    }
    setMessage(outcome === "ok" ? success : t(`books.cover.${outcome}`));
    setPending(false);
    return outcome;
  };

  const saveDesign = async (next: CoverDesign | null) => {
    const outcome = await run(
      "design",
      (revision, key, signal) =>
        setBookCoverDesign(
          client,
          libraryId,
          catalogEntryId,
          revision,
          next === null ? null : formatCoverDesign(next),
          key,
          signal,
        ),
      t("books.cover.designSaved"),
    );
    if (outcome === "ok") setDesign(null);
  };

  const choosePhoto = async (file: File | undefined) => {
    startDraft("photo");
    setMessage(null);
    if (file === undefined) return;
    const loaded =
      file.size > maximumPhotoBytes ? null : await loadCropImage(file);
    if (loaded === null) {
      setMessage(t("books.cover.invalid"));
      return;
    }
    setImage(loaded);
    setCrop(initialCrop);
  };

  const savePhoto = async () => {
    if (image === null) return;
    let blob: Blob;
    try {
      blob = await renderCrop(image, crop);
    } catch {
      setMessage(t("books.cover.invalid"));
      return;
    }
    const file = new File([blob], "cover.jpg", { type: "image/jpeg" });
    const outcome = await run(
      "photo",
      (revision, key, signal) =>
        putBookCover(
          client,
          libraryId,
          catalogEntryId,
          revision,
          file,
          key,
          signal,
        ),
      t("books.cover.saved"),
    );
    if (outcome === "ok") {
      setImage(null);
      if (fileInput.current !== null) fileInput.current.value = "";
    }
  };

  const removePhoto = () =>
    run(
      "remove",
      (revision, key, signal) =>
        deleteBookCover(
          client,
          libraryId,
          catalogEntryId,
          revision,
          key,
          signal,
        ),
      t("books.cover.removed"),
    );

  return (
    <Dialog
      title={t("books.cover.title")}
      closeDisabled={pending}
      onClose={onClose}
    >
      {state === "loading" ? (
        <p role="status" className="text-muted">
          {t("books.cover.loading")}
        </p>
      ) : state === "error" || metadata === null ? (
        <p role="alert" className="text-muted">
          {t("books.cover.metadataUnavailable")}
        </p>
      ) : !metadata.canEdit ? (
        <p className="text-muted">{t("books.cover.readOnly")}</p>
      ) : (
        <div className="stack">
          <div
            className="segmented"
            role="group"
            aria-label={t("books.cover.mode")}
          >
            {(["design", "photo"] as const).map((name) => (
              <button
                key={name}
                type="button"
                aria-pressed={tab === name}
                onClick={() => {
                  setTab(name);
                  setMessage(null);
                }}
              >
                {t(`books.cover.tabs.${name}`)}
              </button>
            ))}
          </div>

          {tab === "design" ? (
            <>
              {metadata.present ? (
                <p className="notice">{t("books.cover.photoOverrides")}</p>
              ) : null}
              <div
                className="design-styles"
                role="group"
                aria-label={t("books.cover.layout")}
              >
                {coverStyles.map((style) => (
                  <button
                    key={style}
                    type="button"
                    aria-pressed={chosen.style === style}
                    disabled={pending}
                    onClick={() => {
                      startDraft("design");
                      setDesign({ ...chosen, style });
                    }}
                  >
                    <BookCover
                      seed={book.title}
                      design={formatCoverDesign({ ...chosen, style })}
                      title={book.title}
                      author={book.author}
                    />
                    <span>{t(`books.cover.styles.${style}`)}</span>
                  </button>
                ))}
              </div>
              <div
                className="swatches"
                role="group"
                aria-label={t("books.cover.colour")}
              >
                {Array.from({ length: clothCount }, (_, color) => (
                  <button
                    key={color}
                    type="button"
                    className={`cloth-${String(color)}`}
                    aria-label={t(`books.cover.colours.${String(color)}`)}
                    aria-pressed={chosen.color === color}
                    disabled={pending}
                    onClick={() => {
                      startDraft("design");
                      setDesign({ ...chosen, color });
                    }}
                  />
                ))}
              </div>
              <div className="flex flex-wrap gap-2">
                <button
                  type="button"
                  className="btn btn--primary"
                  disabled={pending}
                  aria-busy={pending}
                  onClick={() => void saveDesign(chosen)}
                >
                  {t("books.cover.saveDesign")}
                </button>
                {metadata.design == null ? null : (
                  <button
                    type="button"
                    className="btn btn--ghost"
                    disabled={pending}
                    onClick={() => void saveDesign(null)}
                  >
                    {t("books.cover.resetDesign")}
                  </button>
                )}
              </div>
            </>
          ) : (
            <>
              <p className="text-sm text-muted">
                {metadata.present
                  ? t("books.cover.present")
                  : t("books.cover.empty")}
              </p>
              <label className="field">
                <span className="field__label">{t("books.cover.choose")}</span>
                <input
                  ref={fileInput}
                  type="file"
                  accept="image/*"
                  disabled={pending}
                  onChange={(event) => {
                    void choosePhoto(event.target.files?.[0]);
                  }}
                  className="input"
                />
              </label>
              {image === null ? null : (
                <>
                  <CoverCropper
                    image={image}
                    crop={crop}
                    disabled={pending}
                    onChange={(next) => {
                      startDraft("photo");
                      setCrop(next);
                    }}
                  />
                  <p className="text-xs text-muted">{t("books.cover.hint")}</p>
                </>
              )}
              <div className="flex flex-wrap gap-2">
                {image === null ? null : (
                  <button
                    type="button"
                    className="btn btn--primary"
                    disabled={pending}
                    aria-busy={pending}
                    onClick={() => void savePhoto()}
                  >
                    {t("books.cover.save")}
                  </button>
                )}
                {metadata.present ? (
                  <button
                    type="button"
                    className="btn btn--secondary"
                    disabled={pending}
                    onClick={() => void removePhoto()}
                  >
                    {t("books.cover.remove")}
                  </button>
                ) : null}
              </div>
            </>
          )}
          {message === null ? null : (
            <p role="status" className="text-sm text-muted">
              {message}
            </p>
          )}
        </div>
      )}
    </Dialog>
  );
}
