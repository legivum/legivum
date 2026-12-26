import {
  useEffect,
  useRef,
  useState,
  type KeyboardEvent,
  type PointerEvent,
  type Ref,
} from "react";
import { useTranslation } from "react-i18next";

import { useStarsText } from "../state/useStarsText";

const mostStars = 5;
const step = 0.5;
/** Arrow keys walk through values; only the one they stop at is saved. */
const keyboardPauseMs = 700;

const starPath =
  "M12 2.6l2.9 5.95 6.5.95-4.7 4.6 1.1 6.5L12 17.5l-5.8 3.1 1.1-6.5-4.7-4.6 6.5-.95z";

function Star({ filled }: Readonly<{ filled: number }>) {
  return (
    <svg aria-hidden focusable="false" viewBox="0 0 24 24" className="star">
      <path d={starPath} className="star__outline" />
      {filled === 0 ? null : (
        <path
          d={starPath}
          className="star__fill"
          style={{ clipPath: `inset(0 ${String((1 - filled) * 100)}% 0 0)` }}
        />
      )}
    </svg>
  );
}

/** A rating beside other facts about a book: one star and the number. */
export function RatingMark({ stars }: Readonly<{ stars: number }>) {
  const text = useStarsText()(stars);
  return (
    <span className="rating-mark" role="img" aria-label={text.label}>
      <Star filled={1} />
      <span aria-hidden>{text.value}</span>
    </span>
  );
}

function starsAt(event: PointerEvent<HTMLElement>): number {
  const box = event.currentTarget.getBoundingClientRect();
  const share = (event.clientX - box.left) / box.width;
  const halves = Math.ceil(share * mostStars * 2);
  return Math.min(mostStars * 2, Math.max(1, halves)) / 2;
}

// Five stars that behave as one slider: a tap or click takes the half under
// it, a finger can also slide along them, and arrow keys move by a half.
export function StarRating({
  ref,
  label,
  value,
  onChange,
}: Readonly<{
  ref?: Ref<HTMLDivElement>;
  label: string;
  /** Null while the book is not rated. */
  value: number | null;
  onChange: (stars: number) => void;
}>) {
  const { t } = useTranslation();
  const starsText = useStarsText();
  // What the pointer or the keyboard is on, before it is chosen.
  const [draft, setDraft] = useState<number | null>(null);
  const pressed = useRef(false);
  const typed = useRef<{ stars: number; timer: number } | null>(null);
  const change = useRef(onChange);
  useEffect(() => {
    change.current = onChange;
  }, [onChange]);

  const settle = () => {
    if (typed.current === null) return;
    const { stars, timer } = typed.current;
    window.clearTimeout(timer);
    typed.current = null;
    setDraft(null);
    change.current(stars);
  };
  // Leaving the page right after a key press must not lose the choice.
  useEffect(
    () => () => {
      if (typed.current === null) return;
      window.clearTimeout(typed.current.timer);
      change.current(typed.current.stars);
      typed.current = null;
    },
    [],
  );

  const shown = draft ?? value ?? 0;

  const onKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    const from = typed.current?.stars ?? value ?? 0;
    const to = {
      ArrowRight: from + step,
      ArrowUp: from + step,
      ArrowLeft: from - step,
      ArrowDown: from - step,
      PageUp: from + 1,
      PageDown: from - 1,
      Home: step,
      End: mostStars,
    }[event.key];
    if (to === undefined) {
      if (event.key === "Enter") settle();
      return;
    }
    event.preventDefault();
    const stars = Math.min(mostStars, Math.max(step, to));
    if (typed.current !== null) window.clearTimeout(typed.current.timer);
    typed.current = {
      stars,
      timer: window.setTimeout(settle, keyboardPauseMs),
    };
    setDraft(stars);
  };

  return (
    <>
      <div
        ref={ref}
        role="slider"
        tabIndex={0}
        className="star-rating"
        aria-label={label}
        aria-valuemin={0}
        aria-valuemax={mostStars}
        aria-valuenow={shown}
        aria-valuetext={
          shown === 0 ? t("reading.rating.none") : starsText(shown).label
        }
        onKeyDown={onKeyDown}
        onBlur={settle}
        onPointerDown={(event) => {
          if (event.button !== 0) return;
          if (typed.current !== null) window.clearTimeout(typed.current.timer);
          typed.current = null;
          pressed.current = true;
          event.currentTarget.setPointerCapture(event.pointerId);
          setDraft(starsAt(event));
        }}
        onPointerMove={(event) => {
          if (typed.current !== null) return;
          if (pressed.current || event.pointerType === "mouse")
            setDraft(starsAt(event));
        }}
        onPointerUp={(event) => {
          if (!pressed.current) return;
          pressed.current = false;
          setDraft(null);
          onChange(starsAt(event));
        }}
        // The page took the touch over to scroll.
        onPointerCancel={() => {
          pressed.current = false;
          setDraft(null);
        }}
        onPointerLeave={() => {
          if (!pressed.current && typed.current === null) setDraft(null);
        }}
      >
        {Array.from({ length: mostStars }, (_, index) => (
          <Star key={index} filled={Math.min(1, Math.max(0, shown - index))} />
        ))}
      </div>
      {/* Follows the finger, which hides the star under it. */}
      {shown === 0 ? null : (
        <span className="work-rating__value" aria-hidden>
          {starsText(shown).value}
        </span>
      )}
    </>
  );
}
