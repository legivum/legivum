import { useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link, useLoaderData, useNavigate } from "react-router";

import { createLegivumApiClient } from "../../../shared/api/apiClient";
import { useAuth } from "../../identity-access";
import {
  acceptLibraryInvitation,
  acceptNewAccountInvitation,
  inspectLibraryInvitation,
  type InvitationInspection,
} from "../api/libraryApi";

type InspectState = "loading" | "ready" | "invalid" | "rate-limited" | "error";

const inputClass =
  "mt-2 min-h-11 w-full rounded-xl border border-line bg-canvas px-3 text-ink shadow-inner focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand";

export function JoinRoute() {
  const { t, i18n } = useTranslation();
  const navigate = useNavigate();
  const loadedCredential = useLoaderData<string | null>();
  const {
    status: authStatus,
    account,
    apiClient,
    signIn,
    adoptSession,
  } = useAuth();
  const [publicClient] = useState(() =>
    createLegivumApiClient({ baseUrl: window.location.origin }),
  );
  const [credential, setCredential] = useState(loadedCredential);
  const [inspection, setInspection] = useState<InvitationInspection | null>(
    null,
  );
  const [inspectState, setInspectState] = useState<InspectState>(
    credential === null ? "invalid" : "loading",
  );
  const [pending, setPending] = useState(false);
  const [message, setMessage] = useState<string | null>(null);
  const requestVersion = useRef(0);

  useEffect(() => {
    if (credential === null) return;
    const version = ++requestVersion.current;
    const inspect = async () => {
      const outcome = await inspectLibraryInvitation(publicClient, credential);
      if (version !== requestVersion.current) return;
      if (outcome.kind === "ok") {
        setInspection(outcome.invitation);
        setInspectState("ready");
      } else {
        setInspectState(outcome.kind);
      }
    };
    void inspect();
    return () => {
      requestVersion.current += 1;
    };
  }, [credential, publicClient]);

  const acceptExisting = async () => {
    if (credential === null || pending) return;
    setPending(true);
    setMessage(null);
    const outcome = await acceptLibraryInvitation(apiClient, credential);
    setPending(false);
    if (outcome.kind === "accepted") {
      setCredential(null);
      void navigate(`/libraries/${outcome.membership.libraryId}/books`, {
        replace: true,
        state: { libraryName: inspection?.libraryName },
      });
      return;
    }
    setMessage(t(`invitations.join.results.${outcome.kind}`));
  };

  const heading = inspection?.libraryName ?? t("invitations.join.title");
  const activeCredential = credential;
  return (
    <section className="mx-auto min-h-[calc(100dvh-5rem)] w-full max-w-3xl px-5 py-10 sm:px-8 sm:py-16">
      <div className="rounded-3xl border border-line bg-paper/90 p-6 shadow-lg sm:p-10">
        <p className="text-sm font-semibold uppercase tracking-eyebrow text-brand">
          {t("invitations.join.eyebrow")}
        </p>
        <h1 className="mt-3 font-display text-4xl font-semibold tracking-tight text-ink sm:text-5xl">
          {heading}
        </h1>
        {inspectState === "loading" ? (
          <p role="status" className="mt-6 text-muted">
            {t("invitations.join.loading")}
          </p>
        ) : inspectState !== "ready" ||
          inspection === null ||
          activeCredential === null ? (
          <InvitationUnavailable state={inspectState} />
        ) : (
          <>
            <div className="mt-6 grid gap-3 rounded-2xl bg-brand-soft/35 p-5 sm:grid-cols-2">
              <div>
                <p className="text-xs font-semibold uppercase tracking-eyebrow text-muted">
                  {t("invitations.join.role")}
                </p>
                <p className="mt-1 font-semibold text-ink">{inspection.role}</p>
              </div>
              <div>
                <p className="text-xs font-semibold uppercase tracking-eyebrow text-muted">
                  {t("invitations.join.expires")}
                </p>
                <p className="mt-1 font-semibold text-ink">
                  {new Intl.DateTimeFormat(i18n.language, {
                    dateStyle: "medium",
                    timeStyle: "short",
                  }).format(new Date(inspection.expiresAt))}
                </p>
              </div>
            </div>
            {authStatus === "authenticated" ? (
              <div className="mt-7">
                <p className="text-sm leading-6 text-muted">
                  {t("invitations.join.signedIn", {
                    username: account?.username,
                  })}
                </p>
                <button
                  type="button"
                  disabled={pending}
                  onClick={() => void acceptExisting()}
                  className="mt-4 inline-flex min-h-11 items-center rounded-full bg-brand px-6 text-sm font-semibold text-brand-contrast focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-brand disabled:opacity-70"
                >
                  {pending
                    ? t("invitations.join.accepting")
                    : t("invitations.join.acceptExisting")}
                </button>
              </div>
            ) : authStatus === "loading" ? (
              <p role="status" className="mt-7 text-muted">
                {t("auth.loading")}
              </p>
            ) : (
              <div className="mt-7 grid gap-8 md:grid-cols-2">
                {inspection.allowsAccountCreation ? (
                  <NewAccountForm
                    pending={pending}
                    onPending={setPending}
                    credential={activeCredential}
                    client={publicClient}
                    onAccepted={(accepted) => {
                      setCredential(null);
                      adoptSession(accepted);
                      void navigate(`/libraries/${accepted.libraryId}/books`, {
                        replace: true,
                        state: { libraryName: inspection.libraryName },
                      });
                    }}
                  />
                ) : (
                  <div>
                    <h2 className="font-display text-2xl font-semibold text-ink">
                      {t("invitations.join.existingOnlyTitle")}
                    </h2>
                    <p className="mt-2 text-sm leading-6 text-muted">
                      {t("invitations.join.existingOnlyDescription")}
                    </p>
                  </div>
                )}
                <ExistingAccountForm
                  pending={pending}
                  onPending={setPending}
                  signIn={signIn}
                />
              </div>
            )}
            {message === null ? null : (
              <p
                role="alert"
                className="mt-5 text-sm font-semibold text-danger"
              >
                {message}
              </p>
            )}
          </>
        )}
        <Link
          to="/"
          className="mt-8 inline-flex min-h-11 items-center text-sm font-semibold text-brand underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand"
        >
          {t("actions.returnHome")}
        </Link>
      </div>
    </section>
  );
}

function InvitationUnavailable({ state }: { state: InspectState }) {
  const { t } = useTranslation();
  return (
    <div
      role="alert"
      className="mt-7 rounded-2xl border border-line bg-canvas p-5"
    >
      <h2 className="font-display text-2xl font-semibold text-ink">
        {t("invitations.join.unavailableTitle")}
      </h2>
      <p className="mt-2 leading-7 text-muted">
        {state === "rate-limited"
          ? t("invitations.join.rateLimited")
          : state === "error"
            ? t("invitations.join.error")
            : t("invitations.join.unavailableDescription")}
      </p>
    </div>
  );
}

function NewAccountForm({
  pending,
  onPending,
  credential,
  client,
  onAccepted,
}: Readonly<{
  pending: boolean;
  onPending: (pending: boolean) => void;
  credential: string;
  client: ReturnType<typeof createLegivumApiClient>;
  onAccepted: (account: {
    accountId: string;
    username: string;
    isInstanceAdmin: boolean;
    csrfToken: string;
    libraryId: string;
  }) => void;
}>) {
  const { t } = useTranslation();
  const [username, setUsername] = useState("");
  const [password, setPassword] = useState("");
  const [repeatPassword, setRepeatPassword] = useState("");
  const [message, setMessage] = useState<string | null>(null);

  const submit = async () => {
    const canonicalUsername = username.trim();
    if (
      canonicalUsername.length < 3 ||
      canonicalUsername.length > 64 ||
      password.length < 12 ||
      password.length > 128 ||
      password !== repeatPassword
    ) {
      setMessage(
        password !== repeatPassword
          ? t("auth.setup.passwordMismatch")
          : t("invitations.join.newAccountValidation"),
      );
      return;
    }
    onPending(true);
    setMessage(null);
    const outcome = await acceptNewAccountInvitation(
      client,
      credential,
      canonicalUsername,
      password,
    );
    onPending(false);
    if (outcome.kind === "accepted") {
      onAccepted(outcome.account);
      return;
    }
    setMessage(t(`invitations.join.results.${outcome.kind}`));
  };

  return (
    <form
      noValidate
      onSubmit={(event) => {
        event.preventDefault();
        void submit();
      }}
    >
      <h2 className="font-display text-2xl font-semibold text-ink">
        {t("invitations.join.newAccountTitle")}
      </h2>
      <p className="mt-2 text-sm leading-6 text-muted">
        {t("invitations.join.newAccountDescription")}
      </p>
      <JoinInput
        id="join-new-username"
        label={t("auth.setup.usernameLabel")}
        value={username}
        onChange={setUsername}
        autoComplete="username"
      />
      <JoinInput
        id="join-new-password"
        label={t("auth.setup.passwordLabel")}
        value={password}
        onChange={setPassword}
        type="password"
        autoComplete="new-password"
      />
      <JoinInput
        id="join-repeat-password"
        label={t("auth.setup.repeatPasswordLabel")}
        value={repeatPassword}
        onChange={setRepeatPassword}
        type="password"
        autoComplete="new-password"
      />
      <button
        type="submit"
        disabled={pending}
        className="mt-5 inline-flex min-h-11 items-center rounded-full bg-brand px-6 text-sm font-semibold text-brand-contrast disabled:opacity-70"
      >
        {pending
          ? t("invitations.join.accepting")
          : t("invitations.join.createAccount")}
      </button>
      {message === null ? null : (
        <p role="alert" className="mt-3 text-sm font-semibold text-danger">
          {message}
        </p>
      )}
    </form>
  );
}

function ExistingAccountForm({
  pending,
  onPending,
  signIn,
}: Readonly<{
  pending: boolean;
  onPending: (pending: boolean) => void;
  signIn: (username: string, password: string) => Promise<string>;
}>) {
  const { t } = useTranslation();
  const [username, setUsername] = useState("");
  const [password, setPassword] = useState("");
  const [message, setMessage] = useState<string | null>(null);
  const submit = async () => {
    onPending(true);
    setMessage(null);
    const result = await signIn(username, password);
    onPending(false);
    if (result !== "authenticated") {
      setMessage(
        result === "rateLimited"
          ? t("auth.login.rateLimited")
          : result === "invalid"
            ? t("auth.login.invalid")
            : t("auth.login.genericError"),
      );
    }
  };
  return (
    <form
      noValidate
      onSubmit={(event) => {
        event.preventDefault();
        void submit();
      }}
      className="md:border-l md:border-line md:pl-8"
    >
      <h2 className="font-display text-2xl font-semibold text-ink">
        {t("invitations.join.existingAccountTitle")}
      </h2>
      <p className="mt-2 text-sm leading-6 text-muted">
        {t("invitations.join.existingAccountDescription")}
      </p>
      <JoinInput
        id="join-login-username"
        label={t("auth.login.usernameLabel")}
        value={username}
        onChange={setUsername}
        autoComplete="username"
      />
      <JoinInput
        id="join-login-password"
        label={t("auth.login.passwordLabel")}
        value={password}
        onChange={setPassword}
        type="password"
        autoComplete="current-password"
      />
      <button
        type="submit"
        disabled={pending}
        className="mt-5 inline-flex min-h-11 items-center rounded-full border border-line bg-paper px-6 text-sm font-semibold text-ink disabled:opacity-70"
      >
        {pending ? t("auth.login.submitting") : t("auth.login.submit")}
      </button>
      {message === null ? null : (
        <p role="alert" className="mt-3 text-sm font-semibold text-danger">
          {message}
        </p>
      )}
    </form>
  );
}

function JoinInput({
  id,
  label,
  value,
  onChange,
  type = "text",
  autoComplete,
}: Readonly<{
  id: string;
  label: string;
  value: string;
  onChange: (value: string) => void;
  type?: "text" | "password";
  autoComplete: string;
}>) {
  return (
    <label className="mt-4 block text-sm font-semibold text-ink" htmlFor={id}>
      {label}
      <input
        id={id}
        type={type}
        value={value}
        onChange={(event) => {
          onChange(event.target.value);
        }}
        autoComplete={autoComplete}
        required
        className={inputClass}
      />
    </label>
  );
}
