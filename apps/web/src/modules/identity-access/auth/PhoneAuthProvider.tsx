import {
  lazy,
  Suspense,
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type ReactNode,
} from "react";
import { useTranslation } from "react-i18next";

import { LocalBackend } from "../../../local/localBackend";
import { LocalBackendContext } from "../../../local/localBackendContext";
import {
  KeptCopyContext,
  MoveContext,
  type MoveContextValue,
} from "../../../local/move/moveContext";
import type { Mover } from "../../../local/move/mover";
import { nativeLocalStore } from "../../../local/nativeLocalStore";
import { loadRestoreBackup } from "../../phone";
import { createLegivumApiClient } from "../../../shared/api/apiClient";
import { AuthPending } from "../components/AuthPending";
import { AuthContext, type AuthContextValue } from "./authContext";
import { moveAccess } from "./moveAccess";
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
        // After a move the app works with the server, beside the old copy.
        setStarted(
          opened.profile !== null && opened.profile.moved === undefined,
        );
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
  const keptCopy =
    backend instanceof LocalBackend && backend.profile !== null
      ? backend
      : null;
  const signIn = (
    <NativeAuthProvider
      {...(backend === "failed"
        ? {}
        : {
            startOnPhone: start,
            // The old copy is there to go on with.
            restoreOnPhone: keptCopy === null && (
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
  return <KeptCopyContext value={keptCopy}>{signIn}</KeptCopyContext>;
}

/** Loaded only when something is copied: most phones never do. */
function useMoveValue(backend: LocalBackend): MoveContextValue {
  const [mover, setMover] = useState<Mover | null>(null);
  const opening = useRef<Promise<Mover> | null>(null);
  const openMover = useCallback(() => {
    opening.current ??= import("../../../local/move/mover").then((module) => {
      const opened = new module.Mover(backend, moveAccess.connect);
      setMover(opened);
      return opened;
    });
    return opening.current;
  }, [backend]);
  useEffect(() => {
    if (backend.data.all("move").length === 0) return;
    const opened = openMover();
    // Without a connection it waits; a new one is worth another try at once.
    const goOn = () => {
      void opened.then((known) => {
        if (known.state.phase.kind === "waiting") known.goOn();
      });
    };
    void opened.then((known) => {
      known.resume();
    });
    window.addEventListener("online", goOn);
    return () => {
      window.removeEventListener("online", goOn);
    };
  }, [backend, openMover]);
  return useMemo(
    () => ({ access: moveAccess, mover, openMover }),
    [mover, openMover],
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
  const move = useMoveValue(backend);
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
      <MoveContext value={move}>
        <AuthContext value={value}>{children}</AuthContext>
      </MoveContext>
    </LocalBackendContext>
  );
}
