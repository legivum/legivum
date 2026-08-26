import { useCallback, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link, Navigate, useLocation, useParams } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { useAuth } from "../../identity-access";
import { LibraryMembersPanel } from "../components/LibraryMembersPanel";
import {
  createLibraryInvitation,
  listLibraryInvitations,
  revokeLibraryInvitation,
  type LibraryInvitation,
} from "../api/libraryApi";

type ListState = "loading" | "ready" | "forbidden" | "unavailable" | "error";

export function LibraryInvitationsRoute() {
  const { status, apiClient } = useAuth();
  const { libraryId } = useParams();
  const location = useLocation();
  const libraryName = readLibraryName(location.state);

  if (status === "loading") return <InvitationPanelPending />;
  if (status === "setup-required") return <Navigate to="/setup" replace />;
  if (status === "unauthenticated") return <Navigate to="/login" replace />;
  if (status === "error" || libraryId === undefined) {
    return <Navigate to="/libraries" replace />;
  }
  return (
    <AuthenticatedLibraryInvitations
      client={apiClient}
      libraryId={libraryId}
      {...(libraryName === undefined ? {} : { libraryName })}
    />
  );
}

export function AuthenticatedLibraryInvitations({
  client,
  libraryId,
  libraryName,
}: Readonly<{
  client: LegivumApiClient;
  libraryId: string;
  libraryName?: string;
}>) {
  const { t, i18n } = useTranslation();
  const [items, setItems] = useState<readonly LibraryInvitation[]>([]);
  const [nextCursor, setNextCursor] = useState<string | null>(null);
  const [state, setState] = useState<ListState>("loading");
  const [loadingMore, setLoadingMore] = useState(false);
  const [role, setRole] = useState<"Admin" | "Editor" | "Viewer">("Editor");
  const [pending, setPending] = useState(false);
  const [message, setMessage] = useState<string | null>(null);
  const [createdUrl, setCreatedUrl] = useState<string | null>(null);
  const requestVersion = useRef(0);
  const creationAttempt = useRef<{
    readonly id: string;
    readonly role: "Admin" | "Editor" | "Viewer";
  } | null>(null);

  const load = useCallback(
    async (cursor?: string, preserve = false) => {
      const version = ++requestVersion.current;
      if (cursor === undefined && !preserve) setState("loading");
      if (cursor !== undefined) setLoadingMore(true);
      const outcome = await listLibraryInvitations(client, libraryId, cursor);
      if (version !== requestVersion.current) return false;
      setLoadingMore(false);
      if (outcome.kind !== "ok") {
        if (!preserve) {
          setState(
            outcome.kind === "forbidden"
              ? "forbidden"
              : outcome.kind === "not-found"
                ? "unavailable"
                : "error",
          );
        }
        return false;
      }
      setItems((current) =>
        cursor === undefined ? outcome.items : [...current, ...outcome.items],
      );
      setNextCursor(outcome.nextCursor);
      setState("ready");
      return true;
    },
    [client, libraryId],
  );

  useEffect(() => {
    queueMicrotask(() => void load());
    return () => {
      requestVersion.current += 1;
    };
  }, [load]);

  const create = async () => {
    if (pending) return;
    setPending(true);
    setMessage(null);
    setCreatedUrl(null);
    const attempt =
      creationAttempt.current?.role === role
        ? creationAttempt.current
        : { id: crypto.randomUUID(), role };
    creationAttempt.current = attempt;
    const outcome = await createLibraryInvitation(
      client,
      libraryId,
      role,
      attempt.id,
    );
    if (outcome.kind === "created") {
      creationAttempt.current = null;
      const url = `${window.location.origin}/join#${outcome.invitation.credential}`;
      setCreatedUrl(url);
      const refreshed = await load(undefined, true);
      setMessage(
        refreshed
          ? t("invitations.manage.created")
          : t("invitations.manage.createdRefreshError"),
      );
    } else if (outcome.kind === "credential-issued") {
      creationAttempt.current = null;
      await load(undefined, true);
      setMessage(t("invitations.manage.results.credential-issued"));
    } else {
      if (outcome.kind !== "error") creationAttempt.current = null;
      setMessage(t(`invitations.manage.results.${outcome.kind}`));
    }
    setPending(false);
  };

  const revoke = async (invitation: LibraryInvitation) => {
    if (pending) return;
    setPending(true);
    setMessage(null);
    const outcome = await revokeLibraryInvitation(
      client,
      libraryId,
      invitation.id,
      Number(invitation.revision),
    );
    if (outcome === "revoked") {
      setItems((current) =>
        current.filter((item) => item.id !== invitation.id),
      );
      setMessage(t("invitations.manage.revoked"));
    } else {
      setMessage(t(`invitations.manage.results.${outcome}`));
    }
    setPending(false);
  };

  return (
    <section className="mx-auto min-h-[calc(100dvh-5rem)] w-full max-w-6xl px-5 py-8 sm:px-8 sm:py-12 lg:px-12">
      <div className="border-b border-line pb-7">
        <Link
          to={`/libraries/${libraryId}/books`}
          state={{ libraryName }}
          className="inline-flex min-h-11 items-center text-sm font-semibold text-brand underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand"
        >
          {t("invitations.manage.back")}
        </Link>
        <p className="mt-4 text-sm font-semibold uppercase tracking-eyebrow text-brand">
          {t("invitations.manage.eyebrow")}
        </p>
        <h1 className="mt-2 font-display text-4xl font-semibold tracking-tight text-ink sm:text-5xl">
          {libraryName ?? t("invitations.manage.title")}
        </h1>
        <p className="mt-3 max-w-2xl leading-7 text-muted">
          {t("invitations.manage.description")}
        </p>
      </div>

      {state === "loading" ? (
        <InvitationPanelPending />
      ) : state !== "ready" ? (
        <InvitationPanelFailure state={state} onRetry={() => void load()} />
      ) : (
        <div className="mt-8 grid gap-8 lg:grid-cols-[minmax(18rem,24rem)_1fr] lg:items-start">
          <form
            onSubmit={(event) => {
              event.preventDefault();
              void create();
            }}
            className="rounded-2xl border border-line bg-paper/80 p-5 shadow-sm sm:p-6"
          >
            <h2 className="font-display text-2xl font-semibold text-ink">
              {t("invitations.manage.createTitle")}
            </h2>
            <p className="mt-2 text-sm leading-6 text-muted">
              {t("invitations.manage.createDescription")}
            </p>
            <label
              className="mt-5 block text-sm font-semibold text-ink"
              htmlFor="invitation-role"
            >
              {t("invitations.manage.roleLabel")}
              <select
                id="invitation-role"
                value={role}
                onChange={(event) => {
                  setRole(event.target.value as "Admin" | "Editor" | "Viewer");
                }}
                className="mt-2 min-h-11 w-full rounded-xl border border-line bg-canvas px-3 text-ink"
              >
                <option value="Admin">Admin</option>
                <option value="Editor">Editor</option>
                <option value="Viewer">Viewer</option>
              </select>
            </label>
            <button
              type="submit"
              disabled={pending}
              className="mt-5 inline-flex min-h-11 items-center rounded-full bg-brand px-6 text-sm font-semibold text-brand-contrast disabled:opacity-70"
            >
              {pending
                ? t("invitations.manage.creating")
                : t("invitations.manage.create")}
            </button>
            {createdUrl === null ? null : (
              <div className="mt-6 rounded-xl border border-brand/30 bg-brand-soft/35 p-4">
                <p className="text-sm font-semibold text-ink">
                  {t("invitations.manage.copyOnce")}
                </p>
                <textarea
                  readOnly
                  rows={4}
                  value={createdUrl}
                  aria-label={t("invitations.manage.linkLabel")}
                  className="mt-2 w-full resize-none rounded-lg border border-line bg-paper p-3 text-xs text-ink"
                />
                <button
                  type="button"
                  onClick={() => {
                    void navigator.clipboard.writeText(createdUrl).then(() => {
                      setMessage(t("invitations.manage.copied"));
                    });
                  }}
                  className="mt-3 inline-flex min-h-11 items-center rounded-full border border-line bg-paper px-5 text-sm font-semibold text-ink"
                >
                  {t("invitations.manage.copy")}
                </button>
              </div>
            )}
            {message === null ? null : (
              <p
                role="status"
                className="mt-4 text-sm font-semibold text-muted"
              >
                {message}
              </p>
            )}
          </form>

          <div aria-live="polite">
            <h2 className="font-display text-2xl font-semibold text-ink">
              {t("invitations.manage.pendingTitle")}
            </h2>
            {items.length === 0 ? (
              <p className="mt-4 rounded-2xl border border-dashed border-line bg-paper/50 p-7 text-muted">
                {t("invitations.manage.empty")}
              </p>
            ) : (
              <ul className="mt-4 grid gap-3">
                {items.map((invitation) => (
                  <li
                    key={invitation.id}
                    className="rounded-2xl border border-line bg-paper/80 p-5 shadow-sm"
                  >
                    <div className="flex flex-col gap-4 sm:flex-row sm:items-center sm:justify-between">
                      <div>
                        <div className="flex flex-wrap items-center gap-2">
                          <span className="rounded-full bg-brand-soft px-3 py-1 text-xs font-semibold text-brand">
                            {invitation.role}
                          </span>
                          {invitation.effectiveAllowsAccountCreation ? (
                            <span className="text-xs font-semibold text-muted">
                              {t("invitations.manage.newAccountAllowed")}
                            </span>
                          ) : null}
                        </div>
                        <p className="mt-3 text-sm text-muted">
                          {t("invitations.manage.expires", {
                            date: new Intl.DateTimeFormat(i18n.language, {
                              dateStyle: "medium",
                              timeStyle: "short",
                            }).format(new Date(invitation.expiresAt)),
                          })}
                        </p>
                      </div>
                      <button
                        type="button"
                        disabled={pending}
                        onClick={() => void revoke(invitation)}
                        className="inline-flex min-h-11 w-fit items-center rounded-full border border-danger/40 px-5 text-sm font-semibold text-danger disabled:opacity-70"
                      >
                        {t("invitations.manage.revoke")}
                      </button>
                    </div>
                  </li>
                ))}
              </ul>
            )}
            {nextCursor === null ? null : (
              <button
                type="button"
                disabled={loadingMore}
                onClick={() => void load(nextCursor)}
                className="mt-5 inline-flex min-h-11 items-center rounded-full border border-line bg-paper px-6 text-sm font-semibold text-ink"
              >
                {loadingMore
                  ? t("libraries.list.loadingMore")
                  : t("libraries.list.loadMore")}
              </button>
            )}
          </div>
        </div>
      )}
      <LibraryMembersPanel client={client} libraryId={libraryId} />
    </section>
  );
}

function InvitationPanelPending() {
  const { t } = useTranslation();
  return (
    <div
      role="status"
      className="mx-auto mt-8 max-w-6xl rounded-2xl border border-line bg-paper p-8 text-muted"
    >
      {t("invitations.manage.loading")}
    </div>
  );
}

function InvitationPanelFailure({
  state,
  onRetry,
}: Readonly<{ state: ListState; onRetry: () => void }>) {
  const { t } = useTranslation();
  const denied = state === "forbidden" || state === "unavailable";
  return (
    <div
      role="alert"
      className="mt-8 rounded-2xl border border-line bg-paper p-8"
    >
      <h2 className="font-display text-2xl font-semibold text-ink">
        {denied
          ? t("invitations.manage.unavailableTitle")
          : t("invitations.manage.errorTitle")}
      </h2>
      <p className="mt-2 text-muted">
        {denied
          ? t("invitations.manage.unavailableDescription")
          : t("invitations.manage.errorDescription")}
      </p>
      {denied ? null : (
        <button
          type="button"
          onClick={onRetry}
          className="mt-5 text-sm font-semibold text-brand underline"
        >
          {t("libraries.list.retry")}
        </button>
      )}
    </div>
  );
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
