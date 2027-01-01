import { createContext, useContext } from "react";

import type { ServerLayer, WaitingChange } from "./serverLayer";

export interface ServerLayerValue {
  readonly layer: ServerLayer | null;
  /** What the server does not have yet, in the order it was done. */
  readonly waiting: readonly WaitingChange[];
  /** Grows when a screen has to ask again, as after a decision on a conflict. */
  readonly decisions: number;
  /** When the server had everything from here, and this device its answers. */
  readonly inStepAt?: string | null;
}

const nothing: ServerLayerValue = {
  layer: null,
  waiting: [],
  decisions: 0,
};

export const ServerLayerContext = createContext<ServerLayerValue>(nothing);

export const useServerLayer = () => useContext(ServerLayerContext);
