import { useCallback, useMemo, useRef, useState, type ReactNode } from "react";
import { Link } from "react-router";

import { ToastContext, type Notify, type Toast } from "./toastContext";

// Short confirmations for actions taken in place (for example from a book's
// menu), announced politely to assistive technology.
export function ToastProvider({ children }: Readonly<{ children: ReactNode }>) {
  const [toasts, setToasts] = useState<readonly Toast[]>([]);
  const nextId = useRef(0);

  const dismiss = useCallback((id: number) => {
    setToasts((current) => current.filter((toast) => toast.id !== id));
  }, []);

  const notify = useCallback<Notify>(
    (message, action, urgent) => {
      const id = ++nextId.current;
      const actions = action === undefined ? [] : [action].flat();
      setToasts((current) => [
        ...current.slice(-2),
        { id, message, actions, urgent },
      ]);
      // An action that cannot be reached any other way stays longer.
      const seconds = actions.some((item) => "onSelect" in item) ? 12 : 6;
      window.setTimeout(() => {
        dismiss(id);
      }, seconds * 1000);
    },
    [dismiss],
  );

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
            {toast.actions.length === 0 ? null : (
              <span className="toast__actions">
                {toast.actions.map((action) =>
                  "to" in action ? (
                    <Link key={action.label} to={action.to}>
                      {action.label}
                    </Link>
                  ) : (
                    <button
                      key={action.label}
                      type="button"
                      onClick={() => {
                        dismiss(toast.id);
                        action.onSelect();
                      }}
                    >
                      {action.label}
                    </button>
                  ),
                )}
              </span>
            )}
          </div>
        ))}
      </div>
    </ToastContext>
  );
}
