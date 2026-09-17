import { useState } from "react";
import { useTranslation } from "react-i18next";
import { Link, Navigate } from "react-router";

import { AuthMessage } from "../components/AuthMessage";
import { AuthPending } from "../components/AuthPending";
import { useAuth } from "../auth/authContext";

export function HomeRoute() {
  const { status } = useAuth();

  if (status === "loading") {
    return <AuthPending />;
  }
  if (status === "error") {
    return <AuthErrorPanel />;
  }
  if (status === "setup-required") {
    return <Navigate to="/setup" replace />;
  }
  if (status === "unauthenticated") {
    return <Navigate to="/login" replace />;
  }
  return <AuthenticatedHome />;
}

function AuthErrorPanel() {
  const { retry, mode, disconnectInstance } = useAuth();
  const { t } = useTranslation();
  const [changingInstance, setChangingInstance] = useState(false);
  const [changeFailed, setChangeFailed] = useState(false);

  return (
    <section className="mx-auto grid min-h-[calc(100dvh-5rem)] w-full max-w-md content-center px-5 py-12 text-center">
      <div>
        <h1 className="font-display text-3xl font-semibold tracking-tight text-ink">
          {t("auth.error.title")}
        </h1>
        <p className="mt-4 leading-7 text-muted">
          {t("auth.error.description")}
        </p>
        <button
          type="button"
          onClick={retry}
          className="mt-8 inline-flex min-h-11 items-center justify-center rounded-full bg-brand px-6 text-sm font-semibold text-brand-contrast transition-transform hover:-translate-y-0.5 focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-brand"
        >
          {t("auth.error.retry")}
        </button>
        {mode === "native" ? (
          <button
            type="button"
            disabled={changingInstance}
            className="button-secondary mt-4 w-full"
            onClick={() => {
              setChangingInstance(true);
              setChangeFailed(false);
              void disconnectInstance()
                .catch(() => {
                  setChangeFailed(true);
                })
                .finally(() => {
                  setChangingInstance(false);
                });
            }}
          >
            {t("auth.instance.change")}
          </button>
        ) : null}
        {changeFailed ? (
          <AuthMessage>{t("auth.instance.error")}</AuthMessage>
        ) : null}
      </div>
    </section>
  );
}

function AuthenticatedHome() {
  const { account, signOut } = useAuth();
  const { t } = useTranslation();
  const [pending, setPending] = useState(false);
  const [errorMessage, setErrorMessage] = useState<string | undefined>(
    undefined,
  );

  const handleSignOut = async () => {
    setPending(true);
    setErrorMessage(undefined);
    const result = await signOut();
    if (result === "error") {
      // The session was not confirmed revoked; stay signed in and let the user
      // retry rather than pretend the sign-out succeeded on a shared device.
      setErrorMessage(t("auth.shell.signOutError"));
      setPending(false);
    }
  };

  return (
    <section className="home-shell">
      <div className="home-grid">
        <div className="home-intro">
          <p className="home-context">{t("home.eyebrow")}</p>
          <h1 className="home-title">
            <span>{t("home.titleLead")}</span>
            <span>{t("home.titleAccent")}</span>
          </h1>
          <p className="home-description">{t("home.description")}</p>

          <div className="home-actions">
            <Link to="/libraries" className="button-primary">
              {t("home.openLibraries")}
            </Link>
            <Link to="/reading" className="button-secondary">
              {t("home.openReading")}
            </Link>
          </div>
        </div>

        <aside className="home-bookplate" aria-label={t("home.bookTitle")}>
          <div className="home-bookplate__inner">
            <span className="home-bookplate__mark" aria-hidden>
              L
            </span>
            <p className="home-bookplate__title">{t("home.bookTitle")}</p>
            <ul className="home-traits">
              <li>{t("home.traits.private")}</li>
              <li>{t("home.traits.selfHosted")}</li>
              <li>{t("home.traits.openSource")}</li>
            </ul>
          </div>
        </aside>
      </div>

      <div className="home-account">
        {errorMessage === undefined ? null : (
          <div className="w-full">
            <AuthMessage>{errorMessage}</AuthMessage>
          </div>
        )}
        <div className="min-w-0">
          <p className="truncate font-bold text-ink">
            {t("auth.shell.greeting", { username: account?.username ?? "" })}
          </p>
          {account?.isInstanceAdmin === true ? (
            <p className="mt-1 text-sm text-muted">
              {t("auth.shell.adminBadge")}
            </p>
          ) : null}
        </div>
        <button
          type="button"
          onClick={() => {
            void handleSignOut();
          }}
          disabled={pending}
          aria-busy={pending}
          className="button-secondary ms-auto"
        >
          {pending ? t("auth.shell.signingOut") : t("auth.shell.signOut")}
        </button>
      </div>
    </section>
  );
}
