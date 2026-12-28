import { useCallback, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { Navigate, useLocation, useParams } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { PageHeader } from "../../../shared/ui/PageHeader";
import { useAuth } from "../../identity-access";
import { LibraryMembersPanel } from "../components/LibraryMembersPanel";
import { useLibrarySummary } from "../state/useLibrarySummary";
import {
  createLibraryInvitation,
  listLibraryInvitations,
  revokeLibraryInvitation,
  type LibraryInvitation,
} from "../api/libraryApi";
import { createRandomId } from "../../../shared/platform/randomId";
import { copyText } from "../../../shared/platform/copyText";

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
  libraryName?: string | undefined;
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
        : { id: createRandomId(), role };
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

  const summary = useLibrarySummary(client, libraryId, libraryName);
  const name = summary.name ?? undefined;

  return (
    <section className="page page--medium">
      <PageHeader
        crumbs={[
          { label: t("navigation.libraries"), to: "/libraries" },
          {
            label: name ?? t("books.title"),
            to: `/libraries/${libraryId}/books`,
            state: { libraryName: name },
          },
        ]}
        title={t("invitations.manage.open")}
      />

      <LibraryMembersPanel client={client} libraryId={libraryId} />

      <section className="section" aria-labelledby="invitations-title">
        <div className="section__head">
          <h2 id="invitations-title" className="t-h2">
            {t("invitations.manage.pendingTitle")}
          </h2>
        </div>
        {state === "loading" ? (
          <InvitationPanelPending />
        ) : state !== "ready" ? (
          <InvitationPanelFailure state={state} onRetry={() => void load()} />
        ) : (
          <div className="stack" aria-live="polite">
            <form
              onSubmit={(event) => {
                event.preventDefault();
                void create();
              }}
              className="panel stack"
            >
              <p className="field__hint">
                {t("invitations.manage.createDescription")}
              </p>
              <div className="row items-end">
                <div className="field">
                  <label className="field__label" htmlFor="invitation-role">
                    {t("invitations.manage.roleLabel")}
                  </label>
                  <select
                    id="invitation-role"
                    value={role}
                    onChange={(event) => {
                      setRole(
                        event.target.value as "Admin" | "Editor" | "Viewer",
                      );
                    }}
                    className="input"
                  >
                    <option value="Admin">{t("libraries.roles.admin")}</option>
                    <option value="Editor">
                      {t("libraries.roles.editor")}
                    </option>
                    <option value="Viewer">
                      {t("libraries.roles.viewer")}
                    </option>
                  </select>
                </div>
                <button
                  type="submit"
                  disabled={pending}
                  className="btn btn--primary"
                >
                  {pending
                    ? t("invitations.manage.creating")
                    : t("invitations.manage.create")}
                </button>
              </div>
              {createdUrl === null ? null : (
                <div className="notice notice--success">
                  <p>{t("invitations.manage.copyOnce")}</p>
                  <textarea
                    readOnly
                    rows={3}
                    value={createdUrl}
                    aria-label={t("invitations.manage.linkLabel")}
                    className="input mt-2 font-mono text-sm"
                  />
                  <div className="mt-2">
                    <button
                      type="button"
                      onClick={() => {
                        copyText(createdUrl).then(
                          () => {
                            setMessage(t("invitations.manage.copied"));
                          },
                          () => {
                            setMessage(t("invitations.manage.copyFailed"));
                          },
                        );
                      }}
                      className="btn btn--secondary btn--sm"
                    >
                      {t("invitations.manage.copy")}
                    </button>
                  </div>
                </div>
              )}
              {message === null ? null : (
                <p role="status" className="status-text">
                  {message}
                </p>
              )}
            </form>

            {items.length === 0 ? (
              <p className="status-text">{t("invitations.manage.empty")}</p>
            ) : (
              <ul className="item-list">
                {items.map((invitation) => (
                  <li key={invitation.id}>
                    <div className="item-row">
                      <span className="marker marker--brand">
                        {t(`libraries.roles.${invitation.role.toLowerCase()}`, {
                          defaultValue: invitation.role,
                        })}
                      </span>
                      <div className="min-w-0">
                        <p className="m-0">
                          {t("invitations.manage.expires", {
                            date: new Intl.DateTimeFormat(i18n.language, {
                              dateStyle: "medium",
                              timeStyle: "short",
                            }).format(new Date(invitation.expiresAt)),
                          })}
                        </p>
                        {invitation.effectiveAllowsAccountCreation ? (
                          <p className="item-row__meta">
                            {t("invitations.manage.newAccountAllowed")}
                          </p>
                        ) : null}
                      </div>
                      <div className="item-row__end">
                        <button
                          type="button"
                          disabled={pending}
                          onClick={() => void revoke(invitation)}
                          className="btn btn--danger btn--sm"
                        >
                          {t("invitations.manage.revoke")}
                        </button>
                      </div>
                    </div>
                  </li>
                ))}
              </ul>
            )}
            {nextCursor === null ? null : (
              <div>
                <button
                  type="button"
                  disabled={loadingMore}
                  onClick={() => void load(nextCursor)}
                  className="btn btn--secondary"
                >
                  {loadingMore
                    ? t("libraries.list.loadingMore")
                    : t("libraries.list.loadMore")}
                </button>
              </div>
            )}
          </div>
        )}
      </section>
    </section>
  );
}

function InvitationPanelPending() {
  const { t } = useTranslation();
  return (
    <div role="status" className="pending-state">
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
    <div role="alert" className="error-state">
      <h2>
        {denied
          ? t("invitations.manage.unavailableTitle")
          : t("invitations.manage.errorTitle")}
      </h2>
      <p>
        {denied
          ? t("invitations.manage.unavailableDescription")
          : t("invitations.manage.errorDescription")}
      </p>
      {denied ? null : (
        <button
          type="button"
          onClick={onRetry}
          className="btn btn--primary mt-3"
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
