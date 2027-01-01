import { createContext, use, useSyncExternalStore } from "react";

import type { LocalBackend } from "../localBackend";
import type { Mover, MoveServer, MoveState } from "./mover";

export type Connection = MoveServer | "signed-out" | "unreachable";

/** How a phone without a server reaches the one its books go to. */
export interface MoveAccess {
  /** The server and account of an earlier sign-in, if they still answer. */
  readonly connect: () => Promise<Connection>;
  /** Opens the sign-in page; without an address, that of the last server. */
  readonly signIn: (
    address?: Readonly<{ url: string; allowInsecureHttp: boolean }>,
  ) => Promise<Connection | "no-server" | "too-old">;
  /** Ends the session and forgets the server. */
  readonly leave: () => Promise<void>;
}

export interface MoveContextValue {
  readonly access: MoveAccess;
  /** Null until something is copied or its page is opened. */
  readonly mover: Mover | null;
  readonly openMover: () => Promise<Mover>;
}

export const MoveContext = createContext<MoveContextValue | null>(null);
export const useMove = (): MoveContextValue | null => use(MoveContext);

/** The books that stayed on this phone after they went to a server. */
export const KeptCopyContext = createContext<LocalBackend | null>(null);
export const useKeptCopy = (): LocalBackend | null => use(KeptCopyContext);

const nothing = () => () => undefined;
export const useMoveState = (mover: Mover | null): MoveState | null =>
  useSyncExternalStore(mover?.subscribe ?? nothing, () => mover?.state ?? null);
