import { useEffect, useId, useRef, useState, type ReactNode } from "react";

import { Icon, type IconName } from "./Icon";

/**
 * An icon that says in a few words what it means when it is touched. The words
 * open below it and close with Escape, or a touch anywhere else.
 */
export function Hint({
  label,
  icon,
  className = "",
  children,
}: Readonly<{
  label: string;
  icon: IconName;
  className?: string | undefined;
  children: ReactNode;
}>) {
  const id = useId();
  const hint = useRef<HTMLDivElement>(null);
  const [isOpen, setIsOpen] = useState(false);
  useEffect(() => {
    if (!isOpen) return;
    const closeOutside = (event: PointerEvent) => {
      if (hint.current?.contains(event.target as Node) !== true)
        setIsOpen(false);
    };
    const closeOnEscape = (event: KeyboardEvent) => {
      if (event.key === "Escape") setIsOpen(false);
    };
    document.addEventListener("pointerdown", closeOutside);
    document.addEventListener("keydown", closeOnEscape);
    return () => {
      document.removeEventListener("pointerdown", closeOutside);
      document.removeEventListener("keydown", closeOnEscape);
    };
  }, [isOpen]);
  return (
    <div ref={hint} className="hint">
      <button
        type="button"
        className={`btn btn--ghost btn--icon ${className}`}
        aria-label={label}
        aria-expanded={isOpen}
        aria-controls={isOpen ? id : undefined}
        title={label}
        onClick={() => {
          setIsOpen((open) => !open);
        }}
      >
        <Icon name={icon} />
      </button>
      {isOpen ? (
        <div id={id} role="status" className="hint__text">
          {children}
        </div>
      ) : null}
    </div>
  );
}
