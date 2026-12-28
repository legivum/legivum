import {
  useCallback,
  useEffect,
  useEffectEvent,
  useRef,
  useState,
} from "react";
import { useTranslation } from "react-i18next";
import { Navigate } from "react-router";

import { useAuth } from "../../identity-access";
import {
  OfflineEmptyState,
  OfflineSavedNotice,
  useLocalDataStore,
} from "../../../offline";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { Dialog } from "../../../shared/ui/Dialog";
import { Icon } from "../../../shared/ui/Icon";
import { PageHeader } from "../../../shared/ui/PageHeader";
import { useToast } from "../../../shared/ui/toastContext";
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
import { createRandomId } from "../../../shared/platform/randomId";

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
  const [creating, setCreating] = useState(false);
  const notify = useToast();
  const requestVersion = useRef(0);
  const {
    status: localStoreStatus,
    store,
    revision: localRevision,
    leaseRevision: localLeaseRevision,
  } = useLocalDataStore();

  const load = useCallback(
    async (cursor?: string, localOnly = false) => {
      const version = ++requestVersion.current;
      if (cursor === undefined) {
        setListState("loading");
      } else {
        setLoadingMore(true);
      }
      const outcome = localOnly
        ? { kind: "unavailable" as const }
        : await listLibraries(client, cursor);
      if (version !== requestVersion.current) {
        return false;
      }
      setLoadingMore(false);
      if (outcome.kind !== "ok") {
        if (outcome.kind === "unavailable") {
          setOffline(true);
          let cached;
          try {
            cached = await store?.readLibraryPage(null);
          } catch {
            cached = undefined;
          }
          if (version !== requestVersion.current) return false;
          if (cached !== null && cached !== undefined) {
            setItems(cached.items);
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
          } else {
            setNextCursor(null);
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

  const refreshOffline = useEffectEvent(() => {
    if (offline) void load(undefined, true);
  });
  useEffect(() => {
    queueMicrotask(() => {
      refreshOffline();
    });
  }, [localLeaseRevision]);

  const refreshChangedData = useEffectEvent(() => {
    void load(undefined, offline);
  });
  useEffect(() => {
    if (localRevision !== undefined && localRevision > 0)
      queueMicrotask(() => {
        refreshChangedData();
      });
  }, [localRevision]);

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
    <section className="page page--medium">
      {creating && !offline ? (
        <Dialog
          title={t("libraries.create.title")}
          onClose={() => {
            setCreating(false);
          }}
        >
          <CreateLibraryForm
            client={client}
            onCreated={async () => {
              const refreshed = await load();
              setCreating(false);
              notify(
                refreshed
                  ? t("libraries.create.success")
                  : t("libraries.create.refreshError"),
              );
              return refreshed;
            }}
          />
        </Dialog>
      ) : null}
      <PageHeader
        title={t("libraries.title")}
        actions={
          offline ? undefined : (
            <button
              type="button"
              className="btn btn--primary"
              onClick={() => {
                setCreating(true);
              }}
            >
              <Icon name="plus" size={18} />
              {t("libraries.create.open")}
            </button>
          )
        }
      />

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
          <EmptyLibraries
            onCreate={
              offline
                ? undefined
                : () => {
                    setCreating(true);
                  }
            }
          />
        ) : (
          <LibraryList items={items} />
        )}
        {listState === "ready" && nextCursor !== null && !offline ? (
          <div className="mt-6 flex justify-center">
            <button
              type="button"
              disabled={loadingMore}
              aria-busy={loadingMore}
              onClick={() => {
                void load(nextCursor);
              }}
              className="btn btn--secondary"
            >
              {loadingMore
                ? t("libraries.list.loadingMore")
                : t("libraries.list.loadMore")}
            </button>
          </div>
        ) : null}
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
        : createRandomId();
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
      className="fields"
    >
      <p className="field__hint">{t("libraries.create.description")}</p>
      <div className="field">
        <label className="field__label" htmlFor="library-name">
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
          className="input"
        />
        {validationErrors.name === null ? null : (
          <p id="library-name-error" className="field__error">
            {validationErrors.name}
          </p>
        )}
      </div>
      <div className="field">
        <label className="field__label" htmlFor="library-description">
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
          rows={3}
          aria-invalid={validationErrors.description !== null}
          aria-describedby={
            validationErrors.description === null
              ? undefined
              : "library-description-error"
          }
          className="input"
        />
        {validationErrors.description === null ? null : (
          <p id="library-description-error" className="field__error">
            {validationErrors.description}
          </p>
        )}
      </div>
      <div className="row justify-between">
        {message === null ? (
          <span />
        ) : (
          <p className="status-text" role="status">
            {message}
          </p>
        )}
        <button
          type="submit"
          disabled={pending}
          aria-busy={pending}
          className="btn btn--primary"
        >
          {pending
            ? t("libraries.create.submitting")
            : t("libraries.create.submit")}
        </button>
      </div>
    </form>
  );
}
