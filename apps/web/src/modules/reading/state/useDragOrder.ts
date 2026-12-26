import {
  useCallback,
  useEffect,
  useRef,
  useState,
  type CSSProperties,
  type PointerEvent as ReactPointerEvent,
  type RefObject,
} from "react";

import { dropIndex, type RowBox } from "./listOrder";

interface Drag {
  readonly rows: readonly RowBox[];
  readonly from: number;
  readonly to: number;
  readonly distance: number;
}

/** How near the edge of the screen a drag starts to scroll the page. */
const SCROLL_EDGE = 96;
const SCROLL_STEP = 12;

/**
 * Reorders the children of a list by dragging a handle, with a mouse or a
 * finger. The page scrolls while a row is held near its top or bottom, and
 * Escape puts the row back.
 */
export function useDragOrder(
  list: RefObject<HTMLElement | null>,
  onDrop: (from: number, to: number) => void,
) {
  const [drag, setDrag] = useState<Drag | null>(null);
  const stop = useRef<(() => void) | null>(null);

  useEffect(() => () => stop.current?.(), []);

  const start = useCallback(
    (event: ReactPointerEvent<HTMLElement>, from: number) => {
      if (event.button !== 0 || stop.current !== null) return;
      const handle = event.currentTarget;
      const pointer = event.pointerId;
      const rows = Array.from(list.current?.children ?? []).map((row) => {
        const box = row.getBoundingClientRect();
        return { top: box.top + window.scrollY, height: box.height };
      });
      const startY = event.clientY + window.scrollY;
      let clientY = event.clientY;
      let current: Drag = { rows, from, to: from, distance: 0 };
      let frame = 0;

      const update = () => {
        const distance = clientY + window.scrollY - startY;
        current = { rows, from, distance, to: dropIndex(rows, from, distance) };
        setDrag(current);
      };
      const scroll = () => {
        const step =
          clientY < SCROLL_EDGE
            ? -SCROLL_STEP
            : clientY > window.innerHeight - SCROLL_EDGE
              ? SCROLL_STEP
              : 0;
        if (step !== 0) {
          window.scrollBy(0, step);
          update();
        }
        frame = requestAnimationFrame(scroll);
      };
      const move = (moved: PointerEvent) => {
        if (moved.pointerId !== pointer) return;
        clientY = moved.clientY;
        update();
      };
      const finish = () => {
        cancelAnimationFrame(frame);
        handle.removeEventListener("pointermove", move);
        handle.removeEventListener("pointerup", drop);
        handle.removeEventListener("pointercancel", finish);
        window.removeEventListener("keydown", cancel);
        stop.current = null;
        setDrag(null);
      };
      const drop = () => {
        finish();
        if (current.to !== from) onDrop(from, current.to);
      };
      const cancel = (key: KeyboardEvent) => {
        if (key.key === "Escape") finish();
      };

      event.preventDefault();
      handle.setPointerCapture(pointer);
      handle.addEventListener("pointermove", move);
      handle.addEventListener("pointerup", drop);
      handle.addEventListener("pointercancel", finish);
      window.addEventListener("keydown", cancel);
      stop.current = finish;
      setDrag(current);
      frame = requestAnimationFrame(scroll);
    },
    [list, onDrop],
  );

  /** The held row follows the pointer; the rows it passes make room. */
  const styleOf = (index: number): CSSProperties | undefined => {
    if (drag === null) return undefined;
    if (index === drag.from) {
      return { transform: `translateY(${String(drag.distance)}px)` };
    }
    const height = drag.rows[drag.from]?.height ?? 0;
    const shift =
      index > drag.from && index <= drag.to
        ? -height
        : index < drag.from && index >= drag.to
          ? height
          : 0;
    return { transform: `translateY(${String(shift)}px)` };
  };

  return { start, styleOf, held: drag?.from ?? null };
}
