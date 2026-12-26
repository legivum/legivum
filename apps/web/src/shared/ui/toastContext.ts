import { createContext, useContext } from "react";

// A link to the result, or a way to take the action back.
export type ToastAction =
  | Readonly<{ label: string; to: string }>
  | Readonly<{ label: string; onSelect: () => void }>;

export type Toast = Readonly<{
  id: number;
  message: string;
  actions: readonly ToastAction[];
  // Failures the user must act on are announced as alerts.
  urgent?: boolean | undefined;
}>;

export type Notify = (
  message: string,
  action?: ToastAction | readonly ToastAction[],
  urgent?: boolean,
) => void;

export const ToastContext = createContext<Notify>(() => undefined);

export function useToast(): Notify {
  return useContext(ToastContext);
}
