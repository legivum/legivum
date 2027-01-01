import {
  useCallback,
  useId,
  useLayoutEffect,
  useRef,
  useState,
  type KeyboardEvent,
  type ReactNode,
  type ToggleEvent,
} from "react";
import { createPortal } from "react-dom";
import { Link } from "react-router";

import { Icon, type IconName } from "./Icon";

// An actions menu built on the native Popover API: the browser provides the
// top layer, light dismiss, Escape handling and focus return. This component
// adds placement next to its button and arrow-key movement between items.
// Android phones whose web view is older than version 114 have no popovers;
// there the menu opens and closes with the few lines marked "without popovers".
const supportsPopover = () => "popover" in HTMLElement.prototype;

export function Menu({
  label,
  icon = "more",
  text,
  children,
  buttonClassName = "btn btn--ghost btn--icon",
  align = "end",
}: Readonly<{
  label: string;
  icon?: IconName | undefined;
  text?: ReactNode | undefined;
  children: ReactNode;
  buttonClassName?: string | undefined;
  align?: "start" | "end" | undefined;
}>) {
  const id = useId();
  const button = useRef<HTMLButtonElement>(null);
  const menu = useRef<HTMLDivElement>(null);
  const [hasPopover] = useState(supportsPopover);
  const [openWithout, setOpenWithout] = useState(false);

  const place = useCallback(() => {
    const anchor = button.current?.getBoundingClientRect();
    const element = menu.current;
    if (anchor === undefined || element === null) return;
    const margin = 8;
    const { offsetWidth: width, offsetHeight: height } = element;
    let left = align === "end" ? anchor.right - width : anchor.left;
    left = Math.max(margin, Math.min(left, window.innerWidth - width - margin));
    let top = anchor.bottom + 4;
    if (top + height > window.innerHeight - margin) {
      top = Math.max(margin, anchor.top - height - 4);
    }
    element.style.left = `${String(left)}px`;
    element.style.top = `${String(top)}px`;
  }, [align]);

  // Without popovers.
  useLayoutEffect(() => {
    if (!openWithout) return;
    const anchor = button.current;
    const list = menu.current;
    const hide = () => {
      setOpenWithout(false);
    };
    const hideOutside = (event: PointerEvent) => {
      const target = event.target as Node;
      if (list?.contains(target) !== true && !anchor?.contains(target)) hide();
    };
    place();
    list
      ?.querySelector<HTMLElement>('[role="menuitem"]:not(:disabled)')
      ?.focus();
    window.addEventListener("resize", hide);
    window.addEventListener("scroll", hide, true);
    document.addEventListener("pointerdown", hideOutside);
    return () => {
      window.removeEventListener("resize", hide);
      window.removeEventListener("scroll", hide, true);
      document.removeEventListener("pointerdown", hideOutside);
      // As popovers do, unless the reader has gone on to something else.
      const active = document.activeElement;
      if (active === document.body || list?.contains(active) === true)
        anchor?.focus();
    };
  }, [openWithout, place]);

  const onToggle = (event: ToggleEvent<HTMLDivElement>) => {
    if (event.newState !== "open") {
      button.current?.setAttribute("aria-expanded", "false");
      window.removeEventListener("resize", close);
      window.removeEventListener("scroll", close, true);
      return;
    }
    button.current?.setAttribute("aria-expanded", "true");
    place();
    items()[0]?.focus();
    window.addEventListener("resize", close);
    window.addEventListener("scroll", close, true);
  };

  function close() {
    if (!hasPopover) {
      setOpenWithout(false);
      return;
    }
    if (menu.current?.matches(":popover-open") === true) {
      menu.current.hidePopover();
    }
  }

  const items = () =>
    Array.from(
      menu.current?.querySelectorAll<HTMLElement>(
        '[role="menuitem"]:not(:disabled)',
      ) ?? [],
    );

  const onKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    const list = items();
    const index = list.indexOf(document.activeElement as HTMLElement);
    const next =
      event.key === "ArrowDown"
        ? (index + 1) % list.length
        : event.key === "ArrowUp"
          ? (index - 1 + list.length) % list.length
          : event.key === "Home"
            ? 0
            : event.key === "End"
              ? list.length - 1
              : null;
    if (next === null) {
      if (event.key === "Tab" || (event.key === "Escape" && !hasPopover))
        close();
      return;
    }
    event.preventDefault();
    list[next]?.focus();
  };

  const list = (
    <div
      ref={menu}
      id={id}
      {...(hasPopover
        ? { popover: "auto" as const, onToggle }
        : { hidden: !openWithout })}
      role="menu"
      aria-label={label}
      className={hasPopover ? "menu" : "menu menu--without-popover"}
      onKeyDown={onKeyDown}
      onClick={(event) => {
        if ((event.target as HTMLElement).closest('[role="menuitem"]')) {
          close();
        }
      }}
    >
      {children}
    </div>
  );

  return (
    <>
      <button
        ref={button}
        type="button"
        className={buttonClassName}
        {...(hasPopover
          ? { popoverTarget: id, "aria-expanded": "false" as const }
          : {
              "aria-expanded": openWithout,
              onClick: () => {
                setOpenWithout((open) => !open);
              },
            })}
        aria-haspopup="menu"
        aria-label={text === undefined ? label : undefined}
        title={text === undefined ? label : undefined}
      >
        <Icon name={icon} />
        {text}
      </button>
      {/* At the end of the page nothing can cut it off or cover it. */}
      {hasPopover ? list : createPortal(list, document.body)}
    </>
  );
}

export function MenuItem({
  icon,
  children,
  onSelect,
  disabled,
  danger,
}: Readonly<{
  icon?: IconName | undefined;
  children: ReactNode;
  onSelect: () => void;
  disabled?: boolean | undefined;
  danger?: boolean | undefined;
}>) {
  return (
    <button
      type="button"
      role="menuitem"
      tabIndex={-1}
      disabled={disabled}
      className={
        danger === true ? "menu__item menu__item--danger" : "menu__item"
      }
      onClick={onSelect}
    >
      {icon === undefined ? null : <Icon name={icon} size={18} />}
      {children}
    </button>
  );
}

export function MenuLink({
  icon,
  to,
  state,
  children,
}: Readonly<{
  icon?: IconName | undefined;
  to: string;
  state?: unknown;
  children: ReactNode;
}>) {
  return (
    <Link
      to={to}
      state={state}
      role="menuitem"
      tabIndex={-1}
      className="menu__item"
    >
      {icon === undefined ? null : <Icon name={icon} size={18} />}
      {children}
    </Link>
  );
}

export function MenuSeparator() {
  return <div role="separator" className="menu__sep" />;
}

export function MenuLabel({ children }: Readonly<{ children: ReactNode }>) {
  return <div className="menu__label">{children}</div>;
}
