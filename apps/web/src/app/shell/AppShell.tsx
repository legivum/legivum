import {
  lazy,
  Suspense,
  useEffect,
  useMemo,
  useState,
  type SyntheticEvent,
} from "react";
import { useTranslation } from "react-i18next";
import {
  Link,
  Navigate,
  NavLink,
  Outlet,
  ScrollRestoration,
  useLocation,
  useNavigate,
} from "react-router";

import {
  AuthProvider,
  DeleteLocalDataDialog,
  useAuth,
  useHasServer,
} from "../../modules/identity-access";
import { keepPicturesFor } from "../../modules/media";
import { loadPhoneNotices, serverOnlyPaths } from "../../modules/phone";
import { ServerLayerProvider } from "../../local/layer/ServerLayerProvider";
import { useServerLayer } from "../../local/layer/serverLayerContext";
import { useKeptCopy, useMove } from "../../local/move/moveContext";
import { OfflineDataProvider, useLocalDataStore } from "../../offline";
import {
  LanguageMenuItems,
  LanguageSwitcher,
} from "../../shared/i18n/LanguageSwitcher";
import { useDocumentLanguage } from "../../shared/i18n/useDocumentLanguage";
import { BrandMark } from "../../shared/ui/BrandMark";
import { Icon, type IconName } from "../../shared/ui/Icon";
import {
  Menu,
  MenuItem,
  MenuLabel,
  MenuLink,
  MenuSeparator,
} from "../../shared/ui/Menu";
import {
  readThemePreference,
  storeThemePreference,
  themePreferences,
} from "../../shared/ui/themePreference";
import { matchSystemBars } from "../../shared/platform/nativeSystemBars";
import { isNativeAndroidApp } from "../../shared/platform/runtimePlatform";
import { Dialog } from "../../shared/ui/Dialog";
import { ToastProvider } from "../../shared/ui/toast";
import { useToast } from "../../shared/ui/toastContext";
import { OfflineSign } from "./OfflineSign";
import { SyncDialog, SyncNotice } from "./Sync";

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
  const {
    account,
    status,
    instanceOrigin,
    apiClient,
    serverDoor,
    mode,
    sessionVerification,
    confirmLocalData,
  } = useAuth();
  useDocumentLanguage();
  const signedIn = status === "authenticated";
  // Private pictures do not outlive the session they were fetched in.
  useEffect(() => {
    if (!signedIn) keepPicturesFor(null);
  }, [signedIn]);

  // Keyed by value: confirming an offline session keeps its open partition.
  const accountId = signedIn ? account?.accountId : undefined;
  const scope = useMemo(
    () =>
      accountId === undefined
        ? null
        : {
            accountId,
            instanceOrigin: instanceOrigin ?? window.location.origin,
          },
    [accountId, instanceOrigin],
  );

  return (
    // Outside the partition, so a message outlives the session it is about.
    <ToastProvider>
      <OfflineDataProvider
        scope={scope}
        client={apiClient}
        pullEnabled={sessionVerification === "verified"}
        serverless={mode === "local"}
        onLost={confirmLocalData}
      >
        <ServerLayerProvider
          scope={scope}
          door={serverDoor ?? null}
          isVerified={sessionVerification === "verified"}
        >
          <SessionNotices />
          {/* Back returns to the same place; a new page starts at its top. */}
          <ScrollRestoration />
          <div className="min-h-dvh">
            <a className="skip-link" href="#main-content">
              {t("actions.skipToContent")}
            </a>

            <header className="appbar">
              <div className="appbar__inner">
                <Link className="brand" to="/" aria-label="Legivum">
                  <BrandMark className="brand__mark" />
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
                      <OfflineSign />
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

            {signedIn ? (
              <>
                <SessionBanner />
                <MoveNotices />
                <SyncNotice />
              </>
            ) : null}

            <main
              id="main-content"
              className="focus:outline-none"
              tabIndex={-1}
            >
              <CurrentPage />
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
        </ServerLayerProvider>
      </OfflineDataProvider>
    </ToastProvider>
  );
}

const PhoneNotices = lazy(async () => ({
  default: (await loadPhoneNotices()).PhoneNotices,
}));

/** Loaded only on a phone that moves its books to a server, or has. */
function MoveNotices() {
  const mover = useMove()?.mover ?? null;
  const keptCopy = useKeptCopy();
  return mover === null && keptCopy === null ? null : (
    <Suspense>
      <PhoneNotices />
    </Suspense>
  );
}

/** An old link may lead to a page that needs a server. */
function CurrentPage() {
  const { pathname } = useLocation();
  return !useHasServer() && serverOnlyPaths(pathname) ? (
    <Navigate to="/with-a-server" replace />
  ) : (
    <Outlet />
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

/** Turns one-time session messages into toasts. */
function SessionNotices() {
  const { t } = useTranslation();
  const { account, sessionNotice, dismissSessionNotice } = useAuth();
  const notify = useToast();
  const username = account?.username ?? "";
  useEffect(() => {
    if (sessionNotice === null) return;
    notify(
      sessionNotice === "local-sign-out"
        ? t("auth.session.localSignOut")
        : t("auth.session.accountSwitched", { username }),
      undefined,
      true,
    );
    dismissSessionNotice();
  }, [dismissSessionNotice, notify, sessionNotice, t, username]);
  return null;
}

/** States that change what the whole app can do right now. */
export function SessionBanner() {
  const { t } = useTranslation();
  const { signOut } = useAuth();
  const { status, erasure, eraseLocalData } = useLocalDataStore();
  const notify = useToast();
  const [retrying, setRetrying] = useState(false);

  if (status === "erased" && erasure !== undefined)
    return (
      <div className="mx-auto mt-4 w-[min(100%,var(--page-max))] pr-[var(--edge-right)] pl-[var(--edge-left)]">
        <div className="notice notice--warn" role="status">
          <span>{t(`auth.session.erased.${erasure}`)}</span>
          <span className="flex flex-wrap gap-2">
            {erasure === "pending" ? (
              <button
                type="button"
                className="btn btn--secondary btn--sm"
                disabled={retrying}
                onClick={() => {
                  setRetrying(true);
                  void eraseLocalData?.(0)
                    .then((outcome) => {
                      if (outcome.kind === "failed")
                        notify(t("auth.deleteData.failed"), undefined, true);
                    })
                    .finally(() => {
                      setRetrying(false);
                    });
                }}
              >
                {t("auth.session.erased.retry")}
              </button>
            ) : null}
            <button
              type="button"
              className="btn btn--ghost btn--sm"
              onClick={() => void signOut()}
            >
              {t("auth.shell.signOut")}
            </button>
          </span>
        </div>
      </div>
    );
  return null;
}

export function AccountMenu() {
  const { t } = useTranslation();
  const { account, mode, signOut, sessionVerification, recheckSession } =
    useAuth();
  const offline = sessionVerification === "offline-unverified";
  const { status: storeStatus, store, eraseLocalData } = useLocalDataStore();
  const notify = useToast();
  const [deletingCount, setDeletingCount] = useState<number | null>(null);
  const { layer, waiting } = useServerLayer();
  const [isSyncOpen, setIsSyncOpen] = useState(false);
  const [leaving, setLeaving] = useState(false);
  const name = account?.username ?? "";
  const [theme, setTheme] = useState(readThemePreference);

  const leave = () => {
    setLeaving(false);
    void signOut().then((result) => {
      // The session was not confirmed revoked; stay signed in so the user
      // can retry rather than believe a shared device is signed out.
      if (result === "error")
        notify(t("auth.shell.signOutError"), undefined, true);
    });
  };

  const askToDelete = async () => {
    try {
      setDeletingCount((await store?.countUnsyncedInput()) ?? null);
    } catch {
      notify(t("auth.deleteData.failed"), undefined, true);
    }
  };

  return (
    <>
      <Menu
        label={t("ui.account")}
        icon="user"
        buttonClassName="btn btn--ghost btn--icon"
      >
        {mode === "local" ? (
          <>
            <MenuLink to="/backup" icon="archive">
              {t("phone.backup.title")}
            </MenuLink>
            <MenuLink to="/with-a-server" icon="users">
              {t("phone.server.title")}
            </MenuLink>
          </>
        ) : (
          <>
            <MenuLabel>
              <span className="block font-semibold text-ink">{name}</span>
              {account?.isInstanceAdmin === true
                ? t("auth.shell.adminBadge")
                : null}
            </MenuLabel>
            <MenuSeparator />
            <MenuLink to="/assistants" icon="key">
              {t("ui.assistants")}
            </MenuLink>
            <MenuLink to="/export" icon="arrowDown">
              {t("ui.export")}
            </MenuLink>
            <MenuItem
              icon="sync"
              disabled={layer === null}
              onSelect={() => {
                setIsSyncOpen(true);
              }}
            >
              {t("waiting.title")}
            </MenuItem>
          </>
        )}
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
              if (isNativeAndroidApp()) matchSystemBars(preference);
              setTheme(preference);
            }}
          >
            <span className={preference === theme ? "" : "ps-7"}>
              {t(`ui.theme.${preference}`)}
            </span>
          </MenuItem>
        ))}
        {mode === "local" ? null : <MenuSeparator />}
        {mode === "web" ? (
          <MenuItem
            danger
            disabled={storeStatus !== "ready"}
            onSelect={() => void askToDelete()}
          >
            <span className="ps-7">{t("auth.deleteData.action")}</span>
          </MenuItem>
        ) : null}
        {mode === "local" ? null : (
          <MenuItem
            icon="logout"
            onSelect={() => {
              if (waiting.length > 0) setLeaving(true);
              else leave();
            }}
          >
            {t("auth.shell.signOut")}
          </MenuItem>
        )}
      </Menu>
      {isSyncOpen ? (
        <SyncDialog
          recheckSession={offline ? recheckSession : undefined}
          onClose={() => {
            setIsSyncOpen(false);
          }}
        />
      ) : null}
      {leaving ? (
        <Dialog
          title={t("waiting.signOut.title")}
          onClose={() => {
            setLeaving(false);
          }}
        >
          <p className="m-0">
            {t("waiting.signOut.text", { count: waiting.length })}
          </p>
          <div className="mt-5 flex flex-wrap gap-2">
            <button
              type="button"
              className="btn btn--primary"
              onClick={() => {
                setLeaving(false);
              }}
            >
              {t("waiting.signOut.stay")}
            </button>
            <button
              type="button"
              className="btn btn--secondary"
              onClick={leave}
            >
              {t("auth.shell.signOut")}
            </button>
          </div>
        </Dialog>
      ) : null}
      {deletingCount === null ? null : (
        <DeleteLocalDataDialog
          unsyncedCount={deletingCount}
          offline={offline}
          onClose={() => {
            setDeletingCount(null);
          }}
          onConfirm={async (count) => {
            const outcome = (await eraseLocalData?.(count)) ?? {
              kind: "failed" as const,
            };
            // Deleting ends an offline session and closes this dialog with it.
            if (offline && outcome.kind === "blocked")
              notify(t("auth.deleteData.blocked"), undefined, true);
            if (offline && outcome.kind === "failed")
              notify(t("auth.deleteData.failedOffline"), undefined, true);
            return outcome;
          }}
          onDeleted={() => {
            setDeletingCount(null);
            notify(t("auth.deleteData.done"));
          }}
        />
      )}
    </>
  );
}
