import { useMemo, useState, type SyntheticEvent } from "react";
import { useTranslation } from "react-i18next";
import { Link, NavLink, Outlet, useNavigate } from "react-router";

import { AuthProvider, useAuth } from "../../modules/identity-access";
import { ReadingProgressSyncProvider } from "../../modules/reading";
import { OfflineDataProvider } from "../../offline";
import {
  LanguageMenuItems,
  LanguageSwitcher,
} from "../../shared/i18n/LanguageSwitcher";
import { useDocumentLanguage } from "../../shared/i18n/useDocumentLanguage";
import { Icon, type IconName } from "../../shared/ui/Icon";
import { Menu, MenuItem, MenuLabel, MenuSeparator } from "../../shared/ui/Menu";
import {
  readThemePreference,
  storeThemePreference,
  themePreferences,
} from "../../shared/ui/themePreference";
import { ToastProvider } from "../../shared/ui/toast";
import { useToast } from "../../shared/ui/toastContext";

export function AppShell() {
  return (
    <AuthProvider>
      <AuthenticatedAppShell />
    </AuthProvider>
  );
}

const destinations: readonly Readonly<{
  to: string;
  label: string;
  icon: IconName;
  end?: boolean;
  desktop: boolean;
}>[] = [
  {
    to: "/",
    label: "navigation.home",
    icon: "home",
    end: true,
    desktop: false,
  },
  {
    to: "/libraries",
    label: "navigation.libraries",
    icon: "library",
    desktop: true,
  },
  {
    to: "/reading",
    label: "navigation.reading",
    icon: "bookmark",
    desktop: true,
  },
  { to: "/search", label: "navigation.search", icon: "search", desktop: false },
];

function AuthenticatedAppShell() {
  const { t } = useTranslation();
  const { account, status, instanceOrigin, apiClient } = useAuth();
  useDocumentLanguage();
  const signedIn = status === "authenticated";

  const scope = useMemo(
    () =>
      signedIn && account !== null
        ? {
            accountId: account.accountId,
            instanceOrigin: instanceOrigin ?? window.location.origin,
          }
        : null,
    [account, instanceOrigin, signedIn],
  );

  return (
    <OfflineDataProvider scope={scope} client={apiClient}>
      <ReadingProgressSyncProvider>
        <ToastProvider>
          <div className="min-h-dvh">
            <a className="skip-link" href="#main-content">
              {t("actions.skipToContent")}
            </a>

            <header className="appbar">
              <div className="appbar__inner">
                <Link className="brand" to="/" aria-label="Legivum">
                  <span className="brand__mark" aria-hidden>
                    L
                  </span>
                  <span className="brand__name">Legivum</span>
                </Link>

                {signedIn ? (
                  <>
                    <nav
                      className="appnav"
                      aria-label={t("navigation.primary")}
                    >
                      {destinations
                        .filter((item) => item.desktop)
                        .map((item) => (
                          <NavLink
                            key={item.to}
                            to={item.to}
                            end={item.end ?? false}
                          >
                            {t(item.label)}
                          </NavLink>
                        ))}
                    </nav>
                    <HeaderSearch />
                    <div className="appbar__end">
                      <AccountMenu />
                    </div>
                  </>
                ) : (
                  <div className="appbar__end">
                    <LanguageSwitcher />
                  </div>
                )}
              </div>
            </header>

            <main
              id="main-content"
              className="focus:outline-none"
              tabIndex={-1}
            >
              <Outlet />
            </main>

            {signedIn ? (
              <nav className="tabbar" aria-label={t("navigation.primary")}>
                {destinations.map((item) => (
                  <NavLink key={item.to} to={item.to} end={item.end ?? false}>
                    <Icon name={item.icon} size={22} />
                    {t(item.label)}
                  </NavLink>
                ))}
              </nav>
            ) : null}
          </div>
        </ToastProvider>
      </ReadingProgressSyncProvider>
    </OfflineDataProvider>
  );
}

function HeaderSearch() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const submit = (event: SyntheticEvent<HTMLFormElement>) => {
    event.preventDefault();
    const query = new FormData(event.currentTarget).get("q");
    const value = typeof query === "string" ? query.trim() : "";
    void navigate(
      value.length >= 2 ? `/search?q=${encodeURIComponent(value)}` : "/search",
    );
  };
  return (
    <form role="search" className="appbar__search" onSubmit={submit}>
      <Icon name="search" size={18} />
      <input
        name="q"
        type="search"
        className="input"
        placeholder={t("ui.searchPlaceholder")}
        aria-label={t("navigation.search")}
        autoComplete="off"
      />
    </form>
  );
}

function AccountMenu() {
  const { t } = useTranslation();
  const { account, signOut } = useAuth();
  const notify = useToast();
  const name = account?.username ?? "";
  const [theme, setTheme] = useState(readThemePreference);

  return (
    <Menu
      label={t("ui.account")}
      icon="user"
      buttonClassName="btn btn--ghost btn--icon"
    >
      <MenuLabel>
        <span className="block font-semibold text-ink">{name}</span>
        {account?.isInstanceAdmin === true ? t("auth.shell.adminBadge") : null}
      </MenuLabel>
      <MenuSeparator />
      <LanguageMenuItems />
      <MenuSeparator />
      <MenuLabel>{t("ui.theme.label")}</MenuLabel>
      {themePreferences.map((preference) => (
        <MenuItem
          key={preference}
          icon={preference === theme ? "check" : undefined}
          onSelect={() => {
            storeThemePreference(preference);
            setTheme(preference);
          }}
        >
          <span className={preference === theme ? "" : "ps-7"}>
            {t(`ui.theme.${preference}`)}
          </span>
        </MenuItem>
      ))}
      <MenuSeparator />
      <MenuItem
        icon="logout"
        onSelect={() => {
          void signOut().then((result) => {
            // The session was not confirmed revoked; stay signed in so the user
            // can retry rather than believe a shared device is signed out.
            if (result === "error") {
              notify(t("auth.shell.signOutError"), undefined, true);
            }
          });
        }}
      >
        {t("auth.shell.signOut")}
      </MenuItem>
    </Menu>
  );
}
