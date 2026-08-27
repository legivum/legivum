import { useCallback, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link, Navigate } from "react-router";

import { useAuth } from "../../identity-access";
import {
  OfflineEmptyState,
  OfflineSavedNotice,
  useLocalDataStore,
} from "../../../offline";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import {
  createLibrary,
  listLibraries,
  type LibraryListItem,
} from "../api/libraryApi";
import {
  EmptyLibraries,
  LibrariesPending,
  LibraryList,
  ListError,
} from "../components/LibraryListStates";

type ListState = "loading" | "ready" | "error" | "offline-empty";

type RetryableCreate = Readonly<{
  fingerprint: string;
  idempotencyKey: string;
}>;

type CreateValidationErrors = Readonly<{
  name: string | null;
  description: string | null;
}>;

const noCreateValidationErrors: CreateValidationErrors = {
  name: null,
  description: null,
};

export function LibrariesRoute() {
  const { status, apiClient } = useAuth();

  if (status === "loading") {
    return <LibrariesPending />;
  }
  if (status === "setup-required") {
    return <Navigate to="/setup" replace />;
  }
  if (status === "unauthenticated") {
    return <Navigate to="/login" replace />;
  }
  if (status === "error") {
    return <Navigate to="/" replace />;
  }
  return <AuthenticatedLibraries client={apiClient} />;
}

export function AuthenticatedLibraries({
  client,
}: {
  client: LegivumApiClient;
}) {
  const { t } = useTranslation();
  const [items, setItems] = useState<readonly LibraryListItem[]>([]);
  const [nextCursor, setNextCursor] = useState<string | null>(null);
  const [listState, setListState] = useState<ListState>("loading");
  const [offline, setOffline] = useState(false);
  const [offlineFetchedAt, setOfflineFetchedAt] = useState<string | null>(null);
  const [loadingMore, setLoadingMore] = useState(false);
  const requestVersion = useRef(0);
  const { status: localStoreStatus, store } = useLocalDataStore();

  const load = useCallback(
    async (cursor?: string) => {
      const version = ++requestVersion.current;
      if (cursor === undefined) {
        setListState("loading");
      } else {
        setLoadingMore(true);
      }
      const outcome = await listLibraries(client, cursor);
      if (version !== requestVersion.current) {
        return false;
      }
      setLoadingMore(false);
      if (outcome.kind !== "ok") {
        if (outcome.kind === "unavailable") {
          setOffline(true);
          let cached;
          try {
            cached = await store?.readLibraryPage(cursor ?? null);
          } catch {
            cached = undefined;
          }
          if (version !== requestVersion.current) return false;
          if (cached !== null && cached !== undefined) {
            setItems((current) =>
              cursor === undefined
                ? cached.items
                : [...current, ...cached.items],
            );
            setNextCursor(cached.nextCursor);
            setOfflineFetchedAt(cached.fetchedAt);
            setListState("ready");
            return true;
          }
          if (cursor === undefined) {
            setItems([]);
            setNextCursor(null);
            setOfflineFetchedAt(null);
            setListState("offline-empty");
          }
          return false;
        }
        if (outcome.kind !== "unauthorized") {
          setListState("error");
        }
        return false;
      }
      try {
        await store?.replaceLibraryPage({
          cursor: cursor ?? null,
          fetchedAt: new Date().toISOString(),
          items: outcome.items,
          nextCursor: outcome.nextCursor,
        });
      } catch {
        // Local cache failures must not turn a valid server response into an error.
      }
      if (version !== requestVersion.current) return false;
      setItems((current) =>
        cursor === undefined ? outcome.items : [...current, ...outcome.items],
      );
      setNextCursor(outcome.nextCursor);
      setOffline(false);
      setOfflineFetchedAt(null);
      setListState("ready");
      return true;
    },
    [client, store],
  );

  useEffect(() => {
    if (localStoreStatus === "opening") return;
    queueMicrotask(() => {
      void load();
    });
    return () => {
      requestVersion.current += 1;
    };
  }, [load, localStoreStatus]);

  useEffect(() => {
    const reloadOnline = () => {
      void load();
    };
    window.addEventListener("online", reloadOnline);
    return () => {
      window.removeEventListener("online", reloadOnline);
    };
  }, [load]);

  return (
    <section className="mx-auto min-h-[calc(100dvh-5rem)] w-full max-w-7xl px-5 py-10 sm:px-8 sm:py-14 lg:px-12">
      <div className="flex flex-col gap-4 border-b border-line pb-8 sm:flex-row sm:items-end sm:justify-between">
        <div>
          <p className="text-sm font-semibold uppercase tracking-eyebrow text-brand">
            {t("libraries.eyebrow")}
          </p>
          <h1 className="mt-3 font-display text-4xl font-semibold tracking-tight text-ink sm:text-5xl">
            {t("libraries.title")}
          </h1>
          <p className="mt-3 max-w-2xl leading-7 text-muted">
            {t("libraries.description")}
          </p>
        </div>
        <Link
          to="/"
          className="inline-flex min-h-11 w-fit items-center rounded-full border border-line bg-paper px-5 text-sm font-semibold text-ink shadow-sm transition-colors hover:bg-canvas focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand"
        >
          {t("libraries.backHome")}
        </Link>
      </div>

      <div
        className={`mt-8 grid gap-8 lg:items-start ${offline ? "lg:grid-cols-1" : "lg:grid-cols-[minmax(18rem,24rem)_1fr]"}`}
      >
        {offline ? null : (
          <CreateLibraryForm client={client} onCreated={() => load()} />
        )}
        <div aria-live="polite">
          {offlineFetchedAt === null ? null : (
            <OfflineSavedNotice fetchedAt={offlineFetchedAt} />
          )}
          {listState === "loading" ? (
            <LibrariesPending />
          ) : listState === "error" ? (
            <ListError
              onRetry={() => {
                void load();
              }}
            />
          ) : listState === "offline-empty" ? (
            <OfflineEmptyState
              title={t("offline.librariesEmptyTitle")}
              description={t("offline.librariesEmptyDescription")}
              onRetry={() => void load()}
            />
          ) : items.length === 0 ? (
            <EmptyLibraries />
          ) : (
            <LibraryList items={items} />
          )}
          {listState === "ready" && nextCursor !== null && !offline ? (
            <button
              type="button"
              disabled={loadingMore}
              aria-busy={loadingMore}
              onClick={() => {
                void load(nextCursor);
              }}
              className="mt-6 inline-flex min-h-11 items-center justify-center rounded-full border border-line bg-paper px-6 text-sm font-semibold text-ink shadow-sm hover:bg-canvas focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand disabled:opacity-70"
            >
              {loadingMore
                ? t("libraries.list.loadingMore")
                : t("libraries.list.loadMore")}
            </button>
          ) : null}
        </div>
      </div>
    </section>
  );
}

function CreateLibraryForm({
  client,
  onCreated,
}: {
  client: LegivumApiClient;
  onCreated: () => Promise<boolean>;
}) {
  const { t } = useTranslation();
  const [name, setName] = useState("");
  const [description, setDescription] = useState("");
  const [pending, setPending] = useState(false);
  const [message, setMessage] = useState<string | null>(null);
  const [validationErrors, setValidationErrors] =
    useState<CreateValidationErrors>(noCreateValidationErrors);
  const nameInput = useRef<HTMLInputElement>(null);
  const descriptionInput = useRef<HTMLTextAreaElement>(null);
  const retryable = useRef<RetryableCreate | null>(null);

  const submit = async () => {
    const canonicalName = name.trim();
    const nameLength = Array.from(canonicalName).length;
    const descriptionLength = Array.from(description).length;
    const nameIsInvalid =
      nameLength < 1 || nameLength > 120 || /[\r\n\0]/u.test(canonicalName);
    const descriptionIsInvalid =
      descriptionLength > 2_000 || description.includes("\0");
    if (nameIsInvalid || descriptionIsInvalid) {
      retryable.current = null;
      setMessage(null);
      setValidationErrors({
        name: nameIsInvalid ? t("libraries.create.nameValidation") : null,
        description: descriptionIsInvalid
          ? t("libraries.create.descriptionValidation")
          : null,
      });
      queueMicrotask(() => {
        (nameIsInvalid ? nameInput : descriptionInput).current?.focus();
      });
      return;
    }

    setValidationErrors(noCreateValidationErrors);
    const canonicalDescription = description.length === 0 ? null : description;
    const fingerprint = JSON.stringify([canonicalName, canonicalDescription]);
    const idempotencyKey =
      retryable.current?.fingerprint === fingerprint
        ? retryable.current.idempotencyKey
        : crypto.randomUUID();
    retryable.current = { fingerprint, idempotencyKey };
    setPending(true);
    setMessage(null);
    const outcome = await createLibrary(
      client,
      idempotencyKey,
      canonicalName,
      canonicalDescription,
    );
    if (outcome.kind === "created") {
      retryable.current = null;
      setName("");
      setDescription("");
      const refreshed = await onCreated();
      setMessage(
        refreshed
          ? t("libraries.create.success")
          : t("libraries.create.refreshError"),
      );
    } else if (outcome.kind === "unauthorized") {
      return;
    } else {
      if (outcome.kind === "invalid" || outcome.kind === "conflict") {
        retryable.current = null;
      }
      setMessage(
        outcome.kind === "invalid"
          ? t("libraries.create.validation")
          : outcome.kind === "conflict"
            ? t("libraries.create.conflict")
            : t("libraries.create.error"),
      );
    }
    setPending(false);
  };

  return (
    <form
      noValidate
      onSubmit={(event) => {
        event.preventDefault();
        void submit();
      }}
      className="rounded-2xl border border-line bg-paper/80 p-5 shadow-sm backdrop-blur-sm sm:p-6"
    >
      <h2 className="font-display text-2xl font-semibold text-ink">
        {t("libraries.create.title")}
      </h2>
      <p className="mt-2 text-sm leading-6 text-muted">
        {t("libraries.create.description")}
      </p>
      <label
        className="mt-6 block text-sm font-semibold text-ink"
        htmlFor="library-name"
      >
        {t("libraries.create.nameLabel")}
      </label>
      <input
        id="library-name"
        ref={nameInput}
        value={name}
        onChange={(event) => {
          setName(event.target.value);
          setValidationErrors((current) => ({ ...current, name: null }));
        }}
        required
        autoComplete="off"
        aria-invalid={validationErrors.name !== null}
        aria-describedby={
          validationErrors.name === null ? undefined : "library-name-error"
        }
        className="mt-2 min-h-12 w-full rounded-xl border border-line bg-canvas px-4 text-ink outline-none focus:border-brand focus:ring-2 focus:ring-brand-soft"
      />
      {validationErrors.name === null ? null : (
        <p
          id="library-name-error"
          className="mt-2 text-sm leading-6 text-brand"
        >
          {validationErrors.name}
        </p>
      )}
      <label
        className="mt-5 block text-sm font-semibold text-ink"
        htmlFor="library-description"
      >
        {t("libraries.create.descriptionLabel")}
      </label>
      <textarea
        id="library-description"
        ref={descriptionInput}
        value={description}
        onChange={(event) => {
          setDescription(event.target.value);
          setValidationErrors((current) => ({
            ...current,
            description: null,
          }));
        }}
        rows={4}
        aria-invalid={validationErrors.description !== null}
        aria-describedby={
          validationErrors.description === null
            ? undefined
            : "library-description-error"
        }
        className="mt-2 w-full resize-y rounded-xl border border-line bg-canvas px-4 py-3 text-ink outline-none focus:border-brand focus:ring-2 focus:ring-brand-soft"
      />
      {validationErrors.description === null ? null : (
        <p
          id="library-description-error"
          className="mt-2 text-sm leading-6 text-brand"
        >
          {validationErrors.description}
        </p>
      )}
      {message === null ? null : (
        <p className="mt-4 text-sm leading-6 text-muted" role="status">
          {message}
        </p>
      )}
      <button
        type="submit"
        disabled={pending}
        aria-busy={pending}
        className="mt-6 inline-flex min-h-11 w-full items-center justify-center rounded-full bg-brand px-6 text-sm font-semibold text-brand-contrast shadow-sm transition-transform hover:-translate-y-0.5 focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-brand disabled:opacity-70"
      >
        {pending
          ? t("libraries.create.submitting")
          : t("libraries.create.submit")}
      </button>
    </form>
  );
}
