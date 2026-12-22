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

const inputClass = "input mt-1.5";

export function JoinRoute() {
  const { t, i18n } = useTranslation();
  const navigate = useNavigate();
  const loadedCredential = useLoaderData<string | null>();
  const {
    status: authStatus,
    account,
    apiClient,
    signIn,
    runSessionTransition,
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
    <section className="page page--medium">
      <div className="page-head">
        <p className="t-caption m-0 font-semibold text-brand">
          {t("invitations.join.eyebrow")}
        </p>
        <h1 className="t-title serif">{heading}</h1>
      </div>
      <div className="panel">
        {inspectState === "loading" ? (
          <p role="status" className="status-text">
            {t("invitations.join.loading")}
          </p>
        ) : inspectState !== "ready" ||
          inspection === null ||
          activeCredential === null ? (
          <InvitationUnavailable state={inspectState} />
        ) : (
          <>
            <dl className="facts">
              <dt>{t("invitations.join.role")}</dt>
              <dd>
                {t(`libraries.roles.${inspection.role.toLowerCase()}`, {
                  defaultValue: inspection.role,
                })}
              </dd>
              <dt>{t("invitations.join.expires")}</dt>
              <dd>
                {new Intl.DateTimeFormat(i18n.language, {
                  dateStyle: "medium",
                  timeStyle: "short",
                }).format(new Date(inspection.expiresAt))}
              </dd>
            </dl>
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
                  className="btn btn--primary mt-4"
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
                    accept={(username, password) =>
                      runSessionTransition(
                        (signal) =>
                          acceptNewAccountInvitation(
                            createLegivumApiClient({
                              baseUrl: window.location.origin,
                              fetch: (input, init) =>
                                fetch(input, { ...init, signal }),
                            }),
                            activeCredential,
                            username,
                            password,
                          ),
                        (result) =>
                          result.kind === "accepted" ? result.account : null,
                      )
                    }
                    onAccepted={(accepted) => {
                      setCredential(null);
                      void navigate(`/libraries/${accepted.libraryId}/books`, {
                        replace: true,
                        state: { libraryName: inspection.libraryName },
                      });
                    }}
                  />
                ) : (
                  <div>
                    <h2 className="t-h2">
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
              <p role="alert" className="notice notice--error mt-5">
                {message}
              </p>
            )}
          </>
        )}
      </div>
      <Link to="/" className="link t-small mt-6 inline-block">
        {t("actions.returnHome")}
      </Link>
    </section>
  );
}

function InvitationUnavailable({ state }: { state: InspectState }) {
  const { t } = useTranslation();
  return (
    <div role="alert" className="notice notice--warn">
      <h2 className="t-h3 m-0">{t("invitations.join.unavailableTitle")}</h2>
      <p>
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
  accept,
  onAccepted,
}: Readonly<{
  pending: boolean;
  onPending: (pending: boolean) => void;
  accept: (
    username: string,
    password: string,
  ) => Promise<
    | Awaited<ReturnType<typeof acceptNewAccountInvitation>>
    | { readonly kind: "revocation-pending" }
  >;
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
    const outcome = await accept(canonicalUsername, password);
    onPending(false);
    if (outcome.kind === "accepted") {
      onAccepted(outcome.account);
      return;
    }
    if (outcome.kind === "revocation-pending") {
      setMessage(t("auth.session.revocationFailed"));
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
      <h2 className="t-h2">{t("invitations.join.newAccountTitle")}</h2>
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
        className="btn btn--primary mt-5"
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
            : result === "revocation-pending"
              ? t("auth.session.revocationFailed")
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
      <h2 className="t-h2">{t("invitations.join.existingAccountTitle")}</h2>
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
        className="btn btn--secondary mt-5"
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
