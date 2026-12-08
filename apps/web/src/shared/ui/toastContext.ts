import { createContext, useContext } from "react";

export type Toast = Readonly<{
  id: number;
  message: string;
  action?: Readonly<{ label: string; to: string }> | undefined;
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
