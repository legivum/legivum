import { useCallback, useMemo, useRef, useState, type ReactNode } from "react";
import { Link } from "react-router";

import { ToastContext, type Notify, type Toast } from "./toastContext";

// Short confirmations for actions taken in place (for example from a book's
// menu), announced politely to assistive technology.
export function ToastProvider({ children }: Readonly<{ children: ReactNode }>) {
  const [toasts, setToasts] = useState<readonly Toast[]>([]);
  const nextId = useRef(0);

  const notify = useCallback<Notify>((message, action, urgent) => {
    const id = ++nextId.current;
    setToasts((current) => [
      ...current.slice(-2),
      { id, message, action, urgent },
    ]);
    window.setTimeout(() => {
      setToasts((current) => current.filter((toast) => toast.id !== id));
    }, 6000);
  }, []);

  const value = useMemo(() => notify, [notify]);

  return (
    <ToastContext value={value}>
      {children}
      <div className="toasts" aria-live="polite">
        {toasts.map((toast) => (
          <div
            key={toast.id}
            className="toast"
            {...(toast.urgent === true ? { role: "alert" } : {})}
          >
            <span>{toast.message}</span>
            {toast.action === undefined ? null : (
              <Link to={toast.action.to}>{toast.action.label}</Link>
            )}
          </div>
        ))}
      </div>
    </ToastContext>
  );
}
