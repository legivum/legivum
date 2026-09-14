import { useMemo } from "react";
import { useTranslation } from "react-i18next";
import { Link, Outlet } from "react-router";

import { AuthProvider, useAuth } from "../../modules/identity-access";
import { ReadingProgressSyncProvider } from "../../modules/reading";
import { OfflineDataProvider } from "../../offline";
import { LanguageSwitcher } from "../../shared/i18n/LanguageSwitcher";
import { useDocumentLanguage } from "../../shared/i18n/useDocumentLanguage";

export function AppShell() {
  return (
    <AuthProvider>
      <AuthenticatedAppShell />
    </AuthProvider>
  );
}

function AuthenticatedAppShell() {
  const { t } = useTranslation();
  const { account, status, instanceOrigin } = useAuth();
  useDocumentLanguage();

  const scope = useMemo(
    () =>
      status === "authenticated" && account !== null
        ? {
            accountId: account.accountId,
            instanceOrigin: instanceOrigin ?? window.location.origin,
          }
        : null,
    [account, instanceOrigin, status],
  );

  return (
    <OfflineDataProvider scope={scope}>
      <ReadingProgressSyncProvider>
        <div className="min-h-dvh overflow-hidden bg-canvas text-ink">
          <div
            className="pointer-events-none fixed inset-0 opacity-70"
            aria-hidden
          >
            <div className="absolute -right-32 -top-40 size-96 rounded-full bg-accent-soft blur-3xl" />
            <div className="absolute -bottom-48 -left-28 size-96 rounded-full bg-brand-soft blur-3xl" />
          </div>

          <header className="relative z-10 border-b border-line/70">
            <div className="mx-auto flex min-h-20 w-full max-w-7xl items-center justify-between gap-4 px-5 sm:px-8 lg:px-12">
              <Link
                className="group inline-flex items-center gap-3 rounded-md focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-brand"
                to="/"
                aria-label="Legivum"
              >
                <span
                  className="grid size-10 place-items-center rounded-xl bg-brand text-lg font-bold text-brand-contrast shadow-sm transition-transform group-hover:-rotate-2"
                  aria-hidden
                >
                  L
                </span>
                <span className="font-display text-xl font-semibold tracking-tight">
                  Legivum
                </span>
              </Link>

              <nav
                className="flex items-center gap-1.5 sm:gap-3"
                aria-label={t("navigation.utility")}
              >
                <Link
                  className="inline-flex min-h-11 items-center rounded-full px-2 text-xs font-semibold text-muted transition-colors hover:bg-paper hover:text-ink focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand sm:px-3 sm:text-sm"
                  to="/search"
                >
                  {t("navigation.search")}
                </Link>
                <a
                  className="inline-flex min-h-11 items-center rounded-full px-2 text-xs font-semibold text-muted transition-colors hover:bg-paper hover:text-ink focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand sm:px-3 sm:text-sm"
                  href="#main-content"
                >
                  {t("actions.skipToContent")}
                </a>
                <LanguageSwitcher />
              </nav>
            </div>
          </header>

          <main
            id="main-content"
            className="relative z-10 focus:outline-none"
            tabIndex={-1}
          >
            <Outlet />
          </main>
        </div>
      </ReadingProgressSyncProvider>
    </OfflineDataProvider>
  );
}
