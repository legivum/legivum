import { useMemo, type ReactNode } from "react";
import { useTranslation } from "react-i18next";
import { Link, NavLink, Outlet } from "react-router";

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
  const { account, status, instanceOrigin, apiClient } = useAuth();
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
    <OfflineDataProvider scope={scope} client={apiClient}>
      <ReadingProgressSyncProvider>
        <div className="app-shell bg-canvas text-ink">
          <a className="skip-link" href="#main-content">
            {t("actions.skipToContent")}
          </a>

          <header className="app-header">
            <div className="app-header__inner">
              <Link className="brand-lockup" to="/" aria-label="Legivum">
                <span className="brand-mark" aria-hidden>
                  L
                </span>
                <span className="brand-wordmark">Legivum</span>
              </Link>

              <nav className="app-nav" aria-label={t("navigation.utility")}>
                {status === "authenticated" ? (
                  <>
                    <AppNavLink
                      to="/libraries"
                      accessibleName={t("libraries.title")}
                    >
                      {t("home.openLibraries")}
                    </AppNavLink>
                    <AppNavLink
                      to="/reading"
                      accessibleName={t("reading.title")}
                    >
                      {t("home.openReading")}
                    </AppNavLink>
                    <AppNavLink to="/search">
                      {t("navigation.search")}
                    </AppNavLink>
                  </>
                ) : null}
                <LanguageSwitcher />
              </nav>
            </div>
          </header>

          <main id="main-content" className="focus:outline-none" tabIndex={-1}>
            <Outlet />
          </main>
        </div>
      </ReadingProgressSyncProvider>
    </OfflineDataProvider>
  );
}

function AppNavLink({
  to,
  accessibleName,
  children,
}: {
  to: string;
  accessibleName?: string;
  children: ReactNode;
}) {
  return (
    <NavLink
      className="app-nav__link px-2 sm:px-3"
      to={to}
      aria-label={accessibleName}
    >
      {children}
    </NavLink>
  );
}
