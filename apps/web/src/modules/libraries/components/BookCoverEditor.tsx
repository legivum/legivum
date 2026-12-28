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
import { Icon } from "../../../shared/ui/Icon";
import {
  CoverCamera,
  PhotoCorners,
  deleteBookCover,
  flatPhoto,
  getBookCover,
  markCorners,
  putBookCover,
  setBookCoverDesign,
  type BookCoverFailure,
  type BookCoverMetadata,
  type CornerPhoto,
} from "../../media";
import { createRandomId } from "../../../shared/platform/randomId";

type BookCoverEditorProps = Readonly<{
  client: LegivumApiClient;
  libraryId: string;
  catalogEntryId: string;
  book: Readonly<{ title: string; author?: string | undefined }>;
  onClose: () => void;
  onChanged: () => void;
}>;

// Photos larger than this are refused before decoding; the saved picture is a
// JPEG at most 1500 pixels tall, straightened on the device.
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
  const [tab, setTab] = useState<"design" | "photo" | "spine">("design");
  const [design, setDesign] = useState<CoverDesign | null>(null);
  const [picked, setPicked] = useState<CornerPhoto | null>(null);
  // From the camera, already straightened. It is saved at once, and kept only
  // until that worked.
  const [taken, setTaken] = useState<Blob | null>(null);
  const [camera, setCamera] = useState(false);
  // Counts choices, so a photo that opens late cannot replace a newer one.
  const choice = useRef(0);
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

  const url = picked?.photo.url;
  useEffect(
    () => () => {
      if (url !== undefined) URL.revokeObjectURL(url);
    },
    [url],
  );

  const side = tab === "spine" ? "spine" : "front";
  const present =
    metadata !== null &&
    (side === "spine" ? metadata.spinePresent : metadata.present);

  const chosen: CoverDesign = design ??
    parseCoverDesign(metadata?.design) ?? {
      style: "classic",
      color: seedColor(book.title),
    };

  const operationKey = (kind: ChangeKind): string => {
    const existing = operationKeys.current.get(kind);
    if (existing !== undefined) return existing;
    const created = createRandomId();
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
    if (file === undefined) return;
    startDraft("photo");
    setMessage(null);
    setTaken(null);
    const signal = lifetime.current?.signal;
    const current = ++choice.current;
    const marked =
      file.size > maximumPhotoBytes
        ? null
        : await markCorners(file, side).catch(() => null);
    if (signal?.aborted !== false || current !== choice.current) {
      if (marked !== null) URL.revokeObjectURL(marked.photo.url);
      return;
    }
    if (marked === null) setMessage(t("books.cover.invalid"));
    else setPicked(marked);
  };

  const forgetPhoto = () => {
    choice.current += 1;
    startDraft("photo");
    setPicked(null);
    setTaken(null);
    if (fileInput.current !== null) fileInput.current.value = "";
  };

  const savePhoto = async () => {
    if (taken !== null) {
      await store(taken);
      return;
    }
    if (picked === null) return;
    let blob: Blob;
    try {
      blob = flatPhoto(picked).picture;
    } catch {
      setMessage(t("books.cover.invalid"));
      return;
    }
    await store(blob);
  };

  const store = async (blob: Blob) => {
    const file = new File([blob], "cover.jpg", { type: "image/jpeg" });
    const outcome = await run(
      "photo",
      (revision, key, signal) =>
        putBookCover(
          client,
          libraryId,
          catalogEntryId,
          side,
          revision,
          file,
          key,
          signal,
        ),
      t("books.cover.saved"),
    );
    if (outcome === "ok") forgetPhoto();
  };

  const removePhoto = () =>
    run(
      "remove",
      (revision, key, signal) =>
        deleteBookCover(
          client,
          libraryId,
          catalogEntryId,
          side,
          revision,
          key,
          signal,
        ),
      t("books.cover.removed"),
    );

  if (camera)
    return (
      <CoverCamera
        side={side}
        onCapture={(photo) => {
          setCamera(false);
          forgetPhoto();
          setTaken(photo);
          void store(photo);
        }}
        onClose={() => {
          setCamera(false);
        }}
      />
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
            {(["design", "photo", "spine"] as const).map((name) => (
              <button
                key={name}
                type="button"
                aria-pressed={tab === name}
                disabled={pending}
                onClick={() => {
                  setTab(name);
                  startDraft("remove");
                  forgetPhoto();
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
                {t(
                  `books.cover.${side === "spine" ? "spine." : ""}${present ? "present" : "empty"}`,
                )}
              </p>
              <div className="flex flex-wrap gap-2">
                <button
                  type="button"
                  className="btn btn--secondary"
                  disabled={pending}
                  onClick={() => {
                    setCamera(true);
                  }}
                >
                  <Icon name="camera" />
                  {t(
                    side === "spine"
                      ? "intake.find.spine.add"
                      : "intake.find.camera.title",
                  )}
                </button>
                <label className="btn btn--secondary">
                  <Icon name="image" />
                  {t("books.cover.choose")}
                  <input
                    ref={fileInput}
                    type="file"
                    accept="image/*"
                    disabled={pending}
                    onChange={(event) => {
                      void choosePhoto(event.target.files?.[0]);
                    }}
                    className="sr-only"
                  />
                </label>
              </div>
              {picked === null ? null : (
                <PhotoCorners
                  value={picked}
                  disabled={pending}
                  onChange={(next) => {
                    startDraft("photo");
                    setPicked(next);
                  }}
                />
              )}
              <div className="flex flex-wrap gap-2">
                {picked === null && taken === null ? null : (
                  <button
                    type="button"
                    className="btn btn--primary"
                    disabled={pending}
                    aria-busy={pending}
                    onClick={() => void savePhoto()}
                  >
                    {t(
                      side === "spine"
                        ? "books.cover.spine.save"
                        : "books.cover.save",
                    )}
                  </button>
                )}
                {present ? (
                  <button
                    type="button"
                    className="btn btn--secondary"
                    disabled={pending}
                    onClick={() => void removePhoto()}
                  >
                    {t(
                      side === "spine"
                        ? "books.cover.spine.remove"
                        : "books.cover.remove",
                    )}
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
