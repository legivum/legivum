import { createContext, useContext } from "react";

export type Toast = Readonly<{
  id: number;
  message: string;
  // A link to the result, or a way to take the action back.
  action?:
    | Readonly<{ label: string; to: string }>
    | Readonly<{ label: string; onSelect: () => void }>
    | undefined;
  // Failures the user must act on are announced as alerts.
  urgent?: boolean | undefined;
}>;

export type Notify = (
  message: string,
  action?: Toast["action"],
  urgent?: boolean,
) => void;

export const ToastContext = createContext<Notify>(() => undefined);

export function useToast(): Notify {
  return useContext(ToastContext);
}
