import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { Navigate } from "react-router";

import type { LocalBackend } from "../../../local/localBackend";
import { useLocalBackend } from "../../../local/localBackendContext";
import {
  useMove,
  useMoveState,
  type MoveAccess,
} from "../../../local/move/moveContext";
import type { Mover, MoveServer } from "../../../local/move/mover";
import { PageHeader } from "../../../shared/ui/PageHeader";
import { ConnectToServer } from "../move/ConnectToServer";
import { Copying } from "../move/Copying";
import { WhatGoes } from "../move/WhatGoes";

/** Copies the books of this phone to a server, in four pages. */
export function MoveRoute() {
  const backend = useLocalBackend();
  const move = useMove();
  const openMover = move?.openMover;
  useEffect(() => {
    void openMover?.();
  }, [openMover]);
  if (backend === null || move === null || backend.isEmpty)
    return <Navigate to="/" replace />;
  return move.mover === null ? null : (
    <MovePage backend={backend} mover={move.mover} access={move.access} />
  );
}

function MovePage({
  backend,
  mover,
  access,
}: Readonly<{ backend: LocalBackend; mover: Mover; access: MoveAccess }>) {
  const { t } = useTranslation();
  const state = useMoveState(mover);
  const [server, setServer] = useState<MoveServer | null>(null);
  const [isConnected, setIsConnected] = useState(false);
  const isMoving = state !== null && state.phase.kind !== "none";

  // Each of the four is a page of its own for the reader.
  const kind = state?.phase.kind;
  const page = !isMoving ? isConnected : kind === "compared";
  useEffect(() => {
    window.scrollTo(0, 0);
  }, [isMoving, page]);

  // Android may have closed the app behind the sign-in page.
  useEffect(() => {
    if (isMoving) return;
    let active = true;
    access.connect().then(
      (found) => {
        if (active && typeof found !== "string") setServer(found);
      },
      () => undefined,
    );
    return () => {
      active = false;
    };
  }, [access, isMoving]);

  if (isMoving)
    return (
      <Copying backend={backend} mover={mover} state={state} access={access} />
    );
  return (
    <section className="page page--narrow">
      <PageHeader
        title={t("phone.move.title")}
        meta={t(
          server !== null && isConnected
            ? "phone.move.what.subtitle"
            : "phone.move.subtitle",
        )}
      />
      {server !== null && isConnected ? (
        <WhatGoes
          backend={backend}
          mover={mover}
          server={server}
          onBack={() => {
            setIsConnected(false);
          }}
        />
      ) : (
        <ConnectToServer
          backend={backend}
          access={access}
          server={server}
          onServer={setServer}
          onDone={() => {
            setIsConnected(true);
          }}
        />
      )}
    </section>
  );
}
