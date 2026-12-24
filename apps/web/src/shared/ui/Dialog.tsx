import { useEffect, useId, useRef, type ReactNode } from "react";
import { useTranslation } from "react-i18next";

import { Icon } from "./Icon";

// A modal dialog on the native <dialog> element: the browser traps focus,
// closes on Escape, and makes the rest of the page inert. Render it only while
// it is open; unmounting closes it.
export function Dialog({
  title,
  onClose,
  children,
  wide,
  closeDisabled,
}: Readonly<{
  title: string;
  onClose: () => void;
  children: ReactNode;
  wide?: boolean | undefined;
  closeDisabled?: boolean | undefined;
}>) {
  const { t } = useTranslation();
  const ref = useRef<HTMLDialogElement>(null);
  const titleId = useId();

  useEffect(() => {
    const dialog = ref.current;
    // Focus returns to whatever opened the dialog (a menu item hands focus
    // back to its menu button before the dialog mounts).
    const opener =
      document.activeElement instanceof HTMLElement
        ? document.activeElement
        : null;
    if (dialog !== null && !dialog.open) dialog.showModal();
    return () => {
      if (dialog?.open === true) dialog.close();
      if (opener?.isConnected === true) opener.focus();
    };
  }, []);

  return (
    <dialog
      ref={ref}
      className={wide === true ? "dialog dialog--wide" : "dialog"}
      aria-labelledby={titleId}
      onCancel={(event) => {
        // Backing out of a file picker sends the same event from its input.
        if (event.target !== event.currentTarget) return;
        event.preventDefault();
        if (closeDisabled !== true) onClose();
      }}
    >
      <header className="dialog__head">
        <h2 id={titleId}>{title}</h2>
        <button
          type="button"
          className="btn btn--ghost btn--icon"
          aria-label={t("ui.close")}
          disabled={closeDisabled}
          onClick={onClose}
        >
          <Icon name="close" />
        </button>
      </header>
      <div className="dialog__body">{children}</div>
    </dialog>
  );
}
