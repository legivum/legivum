import { createContext, useContext } from "react";

import type { LocalBackend } from "./localBackend";

export const LocalBackendContext = createContext<LocalBackend | null>(null);

/** The books on this phone; `null` when they are on a server. */
export const useLocalBackend = (): LocalBackend | null =>
  useContext(LocalBackendContext);
