import {
  useEffect,
  useEffectEvent,
  useLayoutEffect,
  useRef,
  useState,
  type RefObject,
} from "react";

import { isNativeAndroidApp } from "../../../shared/platform/runtimePlatform";

/** Covers in a row on a phone; wider screens and the shelf scale with it. */
export const FEWEST_IN_ROW = 2;
export const MOST_IN_ROW = 5;
const USUAL_IN_ROW = 3;
const storageKey = "legivum.libraryDensity";

// How far two fingers move, as a share of their distance, for one step.
const STEP = 1.35;

function clamp(inRow: number): number {
  return Math.min(MOST_IN_ROW, Math.max(FEWEST_IN_ROW, inRow));
}

function readStored(): number {
  try {
    const stored = Number(window.localStorage.getItem(storageKey));
    return Number.isInteger(stored) && stored > 0
      ? clamp(stored)
      : USUAL_IN_ROW;
  } catch {
    return USUAL_IN_ROW;
  }
}

interface Anchor {
  readonly book: Element;
  readonly top: number;
}

/**
 * How many books share a row. In the app two fingers change it, where they
 * would zoom a web page; browsers keep their own zoom.
 */
export function useLibraryDensity(list: RefObject<HTMLElement | null>) {
  const [inRow, setInRow] = useState(readStored);
  const anchor = useRef<Anchor | null>(null);

  const step = (by: number, x?: number, y?: number) => {
    // The book between the fingers, or the first one in view, stays put.
    const books = [...(list.current?.querySelectorAll("li") ?? [])];
    const near =
      x === undefined || y === undefined
        ? undefined
        : document.elementFromPoint(x, y)?.closest("li");
    const book =
      books.find((one) => one === near) ??
      books.find((one) => one.getBoundingClientRect().bottom > 80);
    anchor.current =
      book === undefined
        ? null
        : { book, top: book.getBoundingClientRect().top };
    setInRow((current) => clamp(current + by));
  };
  const pinch = useEffectEvent(step);

  useLayoutEffect(() => {
    const held = anchor.current;
    anchor.current = null;
    if (held?.book.isConnected === true && window.scrollY > 0)
      window.scrollBy(0, held.book.getBoundingClientRect().top - held.top);
    try {
      window.localStorage.setItem(storageKey, String(inRow));
    } catch {
      // The choice simply is not remembered.
    }
  }, [inRow]);

  useEffect(() => {
    const element = list.current;
    if (element === null || !isNativeAndroidApp()) return;
    let from: number | null = null;
    const apart = ([one, two]: TouchList) =>
      one === undefined || two === undefined
        ? 0
        : Math.hypot(one.clientX - two.clientX, one.clientY - two.clientY);
    const start = (event: TouchEvent) => {
      from = event.touches.length === 2 ? apart(event.touches) : null;
    };
    const move = (event: TouchEvent) => {
      if (from === null || from === 0 || event.touches.length !== 2) return;
      event.preventDefault();
      const now = apart(event.touches);
      const by = now > from * STEP ? -1 : now < from / STEP ? 1 : 0;
      if (by === 0) return;
      from = now;
      const [one, two] = event.touches;
      pinch(
        by,
        ((one?.clientX ?? 0) + (two?.clientX ?? 0)) / 2,
        ((one?.clientY ?? 0) + (two?.clientY ?? 0)) / 2,
      );
    };
    element.addEventListener("touchstart", start, { passive: true });
    element.addEventListener("touchmove", move, { passive: false });
    element.addEventListener("touchend", start, { passive: true });
    element.addEventListener("touchcancel", start, { passive: true });
    return () => {
      element.removeEventListener("touchstart", start);
      element.removeEventListener("touchmove", move);
      element.removeEventListener("touchend", start);
      element.removeEventListener("touchcancel", start);
    };
  }, [list]);

  return { inRow, step };
}
