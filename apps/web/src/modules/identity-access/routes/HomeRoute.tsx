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
  const { retry } = useAuth();
  const { t } = useTranslation();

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
    <section className="mx-auto grid min-h-[calc(100dvh-5rem)] w-full max-w-3xl content-center gap-10 px-5 py-16 sm:px-8">
      <div className="max-w-2xl">
        <p className="text-sm font-semibold uppercase tracking-eyebrow text-brand">
          {t("home.eyebrow")}
        </p>
        <h1 className="mt-4 text-balance font-display text-[clamp(2.5rem,8vw,5rem)] font-semibold leading-[0.95] tracking-[-0.04em] text-ink">
          {t("home.titleLead")}
          <span className="block text-brand">{t("home.titleAccent")}</span>
        </h1>
        <p className="mt-6 max-w-xl text-pretty text-lg leading-8 text-muted">
          {t("home.description")}
        </p>
      </div>

      <div className="rounded-2xl border border-line bg-paper/70 p-6 shadow-sm">
        {errorMessage === undefined ? null : (
          <div className="mb-4">
            <AuthMessage>{errorMessage}</AuthMessage>
          </div>
        )}
        <div className="flex flex-wrap items-center gap-4">
          <div className="min-w-0">
            <p className="truncate font-medium text-ink">
              {t("auth.shell.greeting", { username: account?.username ?? "" })}
            </p>
            {account?.isInstanceAdmin === true ? (
              <p className="text-sm text-muted">{t("auth.shell.adminBadge")}</p>
            ) : null}
          </div>
          <button
            type="button"
            onClick={() => {
              void handleSignOut();
            }}
            disabled={pending}
            aria-busy={pending}
            className="ms-auto inline-flex min-h-11 items-center justify-center rounded-full border border-line bg-paper px-5 text-sm font-semibold text-ink shadow-sm transition-colors hover:bg-canvas focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand disabled:opacity-70"
          >
            {pending ? t("auth.shell.signingOut") : t("auth.shell.signOut")}
          </button>
        </div>
      </div>

      <div className="flex flex-wrap gap-3">
        <Link
          to="/libraries"
          className="inline-flex min-h-12 w-fit items-center justify-center rounded-full bg-brand px-7 text-sm font-semibold text-brand-contrast shadow-sm transition-transform hover:-translate-y-0.5 focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-brand"
        >
          {t("home.openLibraries")}
        </Link>
        <Link
          to="/reading"
          className="inline-flex min-h-12 w-fit items-center justify-center rounded-full border border-line bg-paper px-7 text-sm font-semibold text-ink shadow-sm transition-transform hover:-translate-y-0.5 focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-brand"
        >
          {t("home.openReading")}
        </Link>
      </div>
    </section>
  );
}
