import { useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import {
  deleteBookCover,
  getBookCover,
  putBookCover,
  type BookCoverMetadata,
} from "../api/bookCoverApi";

type BookCoverEditorProps = Readonly<{
  client: LegivumApiClient;
  libraryId: string;
  catalogEntryId: string;
  onClose: () => void;
  onChanged: () => void;
}>;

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
  onClose,
  onChanged,
}: BookCoverEditorProps) {
  const { t } = useTranslation();
  const dialog = useRef<HTMLDialogElement>(null);
  const fileInput = useRef<HTMLInputElement>(null);
  const uploadKey = useRef<string | null>(null);
  const removeKey = useRef<string | null>(null);
  const lifetime = useRef<AbortController | null>(null);
  const [metadata, setMetadata] = useState<BookCoverMetadata | null>(null);
  const [state, setState] = useState<"loading" | "ready" | "error">("loading");
  const [pending, setPending] = useState(false);
  const [message, setMessage] = useState<string | null>(null);

  useEffect(() => {
    const element = dialog.current;
    const returnFocus =
      document.activeElement instanceof HTMLElement
        ? document.activeElement
        : null;
    if (element !== null && !element.open) element.showModal();
    return () => {
      if (element?.open) element.close();
      if (returnFocus?.isConnected) returnFocus.focus();
    };
  }, []);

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
        setState("ready");
      } else {
        setState("error");
      }
    });
    return () => {
      controller.abort();
    };
  }, [catalogEntryId, client, libraryId]);

  const refresh = async (signal: AbortSignal) => {
    const outcome = await getBookCover(
      client,
      libraryId,
      catalogEntryId,
      signal,
    );
    if (signal.aborted) return;
    if (outcome.kind === "ok") setMetadata(outcome.metadata);
    onChanged();
  };

  const upload = async () => {
    const signal = lifetime.current?.signal;
    const file = fileInput.current?.files?.[0];
    if (metadata === null || pending || signal === undefined) return;
    const cancelled = () => signal.aborted;
    if (cancelled()) return;
    if (file === undefined) {
      setMessage(t("books.cover.invalid"));
      fileInput.current?.focus();
      return;
    }
    setPending(true);
    setMessage(null);
    const outcome = await putBookCover(
      client,
      libraryId,
      catalogEntryId,
      metadata.revision,
      file,
      (uploadKey.current ??= crypto.randomUUID()),
      signal,
    );
    if (cancelled()) return;
    if (outcome === "ok") {
      uploadKey.current = null;
      if (fileInput.current !== null) fileInput.current.value = "";
      await refresh(signal);
      if (cancelled()) return;
      setMessage(t("books.cover.saved"));
    } else {
      setMessage(t(`books.cover.${outcome}`));
      if (outcome === "conflict") {
        uploadKey.current = null;
        await refresh(signal);
      }
    }
    if (!cancelled()) setPending(false);
  };

  const remove = async () => {
    const signal = lifetime.current?.signal;
    if (
      metadata === null ||
      !metadata.present ||
      pending ||
      signal === undefined
    )
      return;
    const cancelled = () => signal.aborted;
    if (cancelled()) return;
    setPending(true);
    setMessage(null);
    const outcome = await deleteBookCover(
      client,
      libraryId,
      catalogEntryId,
      metadata.revision,
      (removeKey.current ??= crypto.randomUUID()),
      signal,
    );
    if (cancelled()) return;
    if (outcome === "ok") {
      removeKey.current = null;
      await refresh(signal);
      if (cancelled()) return;
      setMessage(t("books.cover.removed"));
    } else {
      setMessage(t(`books.cover.${outcome}`));
      if (outcome === "conflict") {
        removeKey.current = null;
        await refresh(signal);
      }
    }
    if (!cancelled()) setPending(false);
  };

  return (
    <dialog
      ref={dialog}
      aria-labelledby="book-cover-editor-title"
      onCancel={(event) => {
        event.preventDefault();
        if (!pending) onClose();
      }}
      className="fixed inset-0 m-0 h-full max-h-none w-full max-w-none overflow-y-auto bg-transparent p-4 backdrop:bg-ink/35 sm:p-8"
    >
      <section className="mx-auto w-full max-w-xl rounded-2xl border border-line bg-paper p-5 shadow-xl sm:p-7">
        <div className="flex items-start justify-between gap-4">
          <h2
            id="book-cover-editor-title"
            className="font-display text-2xl font-semibold text-ink"
          >
            {t("books.cover.title")}
          </h2>
          <button
            type="button"
            disabled={pending}
            onClick={onClose}
            className="button-secondary"
          >
            {t("books.cover.close")}
          </button>
        </div>
        {state === "loading" ? (
          <p role="status" className="mt-5 text-muted">
            {t("books.cover.loading")}
          </p>
        ) : state === "error" || metadata === null ? (
          <p role="alert" className="mt-5 text-muted">
            {t("books.cover.metadataUnavailable")}
          </p>
        ) : (
          <div className="mt-5 space-y-4">
            <p className="text-sm text-muted">
              {metadata.present
                ? t("books.cover.present")
                : t("books.cover.empty")}
            </p>
            {metadata.canEdit ? (
              <>
                <label
                  htmlFor="private-cover-file"
                  className="block text-sm font-semibold text-ink"
                >
                  {t("books.cover.choose")}
                </label>
                <input
                  id="private-cover-file"
                  ref={fileInput}
                  type="file"
                  accept="image/jpeg,image/png"
                  disabled={pending}
                  onChange={() => {
                    uploadKey.current = null;
                  }}
                  className="field-control w-full"
                />
                <p className="text-xs text-muted">{t("books.cover.hint")}</p>
                <div className="flex flex-wrap gap-3">
                  <button
                    type="button"
                    disabled={pending}
                    aria-busy={pending}
                    onClick={() => void upload()}
                    className="button-primary"
                  >
                    {t("books.cover.save")}
                  </button>
                  {metadata.present ? (
                    <button
                      type="button"
                      disabled={pending}
                      onClick={() => void remove()}
                      className="button-secondary"
                    >
                      {t("books.cover.remove")}
                    </button>
                  ) : null}
                </div>
              </>
            ) : (
              <p className="text-sm text-muted">{t("books.cover.readOnly")}</p>
            )}
            {message === null ? null : (
              <p role="status" className="text-sm text-muted">
                {message}
              </p>
            )}
          </div>
        )}
      </section>
    </dialog>
  );
}
