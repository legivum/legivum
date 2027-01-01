import {
  lazy,
  Suspense,
  useCallback,
  useEffect,
  useMemo,
  useState,
  type ReactNode,
} from "react";
import { useTranslation } from "react-i18next";

import { LocalBackend } from "../../../local/localBackend";
import { LocalBackendContext } from "../../../local/localBackendContext";
import { nativeLocalStore } from "../../../local/nativeLocalStore";
import { loadRestoreBackup } from "../../phone";
import { createLegivumApiClient } from "../../../shared/api/apiClient";
import { AuthPending } from "../components/AuthPending";
import { AuthContext, type AuthContextValue } from "./authContext";
import { NativeAuthProvider } from "./NativeAuthProvider";

const RestoreBackup = lazy(async () => ({
  default: (await loadRestoreBackup()).RestoreBackup,
}));

/** Chooses between the books on this phone and those of a server. */
export function PhoneAuthProvider({ children }: { children: ReactNode }) {
  const { t } = useTranslation();
  const [backend, setBackend] = useState<LocalBackend | "opening" | "failed">(
    "opening",
  );
  const [started, setStarted] = useState(false);

  useEffect(() => {
    let active = true;
    LocalBackend.open(nativeLocalStore).then(
      (opened) => {
        if (!active) return;
        setBackend(opened);
        setStarted(opened.profile !== null);
      },
      () => {
        if (active) setBackend("failed");
      },
    );
    return () => {
      active = false;
    };
  }, []);

  const start = useCallback(async () => {
    if (!(backend instanceof LocalBackend)) throw new Error("No local store.");
    await backend.begin();
    setStarted(true);
  }, [backend]);

  if (backend === "opening") return <AuthPending />;
  if (backend instanceof LocalBackend && started)
    return <LocalAuthProvider backend={backend}>{children}</LocalAuthProvider>;
  return (
    <NativeAuthProvider
      {...(backend === "failed"
        ? {}
        : {
            startOnPhone: start,
            restoreOnPhone: (
              <Suspense>
                <RestoreBackup
                  backend={backend}
                  onRestored={() => {
                    setStarted(true);
                  }}
                />
                <p className="field__hint">{t("auth.place.restoreHint")}</p>
              </Suspense>
            ),
          })}
    >
      {children}
    </NativeAuthProvider>
  );
}

const nothing = () => undefined;
const unavailable = () => Promise.resolve("error" as const);

function LocalAuthProvider({
  backend,
  children,
}: {
  backend: LocalBackend;
  children: ReactNode;
}) {
  const value = useMemo<AuthContextValue>(() => {
    const origin = "https://localhost";
    return {
      status: "authenticated",
      account: {
        accountId: backend.profile?.id ?? "",
        username: "",
        isInstanceAdmin: false,
      },
      setupTokenPresent: false,
      setupCodeAccepted: false,
      apiClient: createLegivumApiClient({
        baseUrl: origin,
        fetch: backend.fetch,
      }),
      mode: "local",
      instanceOrigin: origin,
      retry: nothing,
      signIn: unavailable,
      signInNative: unavailable,
      configureInstance: unavailable,
      disconnectInstance: () => Promise.resolve(),
      completeSetup: unavailable,
      signOut: unavailable,
      sessionVerification: "verified",
      pendingRevocation: "none",
      sessionNotice: null,
      dismissSessionNotice: nothing,
      runSessionTransition: (request) => request(null),
      confirmLocalData: () => Promise.resolve("reopen" as const),
    };
  }, [backend]);
  return (
    <LocalBackendContext value={backend}>
      <AuthContext value={value}>{children}</AuthContext>
    </LocalBackendContext>
  );
}
