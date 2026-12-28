import {
  useEffect,
  useRef,
  useState,
  type KeyboardEvent,
  type PointerEvent,
  type Ref,
} from "react";
import { useTranslation } from "react-i18next";

import { Icon } from "../../../shared/ui/Icon";
import { useStarsText } from "../state/useStarsText";

const mostStars = 5;
const step = 0.25;
/** A finger covers more than a quarter, so a plain tap takes a half. */
const tapStep = 0.5;
/** From here on a touch slides instead of tapping. */
const slideFromPixels = 6;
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

function starsAt(event: PointerEvent<HTMLElement>, size: number): number {
  const box = event.currentTarget.getBoundingClientRect();
  const share = (event.clientX - box.left) / box.width;
  const steps = Math.ceil((share * mostStars) / size) * size;
  return Math.min(mostStars, Math.max(size, steps));
}

// Five stars that behave as one slider in quarters: a mouse takes the quarter
// under it, a finger slides to one or taps a half, arrow keys and the two
// buttons beside the number move by one.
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
  // Where a finger came down, until it slides; null for anything finer.
  const tappedAt = useRef<number | null>(null);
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
  const under = (event: PointerEvent<HTMLElement>) => {
    if (
      tappedAt.current !== null &&
      Math.abs(event.clientX - tappedAt.current) >= slideFromPixels
    )
      tappedAt.current = null;
    return starsAt(event, tappedAt.current === null ? step : tapStep);
  };
  /** Shows the value and saves it once no other step follows. */
  const walkTo = (to: number) => {
    const stars = Math.min(mostStars, Math.max(step, to));
    if (typed.current !== null) window.clearTimeout(typed.current.timer);
    typed.current = {
      stars,
      timer: window.setTimeout(settle, keyboardPauseMs),
    };
    setDraft(stars);
  };
  const walkBy = (by: number) => {
    walkTo((typed.current?.stars ?? value ?? 0) + by);
  };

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
    walkTo(to);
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
          tappedAt.current =
            event.pointerType === "touch" ? event.clientX : null;
          event.currentTarget.setPointerCapture(event.pointerId);
          setDraft(under(event));
        }}
        onPointerMove={(event) => {
          if (typed.current !== null) return;
          if (pressed.current || event.pointerType === "mouse")
            setDraft(under(event));
        }}
        onPointerUp={(event) => {
          if (!pressed.current) return;
          pressed.current = false;
          setDraft(null);
          onChange(under(event));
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
        <span className="work-rating__fine">
          <button
            type="button"
            className="btn btn--ghost btn--sm btn--icon"
            aria-label={t("reading.rating.less")}
            title={t("reading.rating.less")}
            onClick={() => {
              walkBy(-step);
            }}
          >
            <Icon name="minus" size={16} />
          </button>
          <span className="work-rating__value" aria-hidden>
            {starsText(shown).value}
          </span>
          <button
            type="button"
            className="btn btn--ghost btn--sm btn--icon"
            aria-label={t("reading.rating.more")}
            title={t("reading.rating.more")}
            onClick={() => {
              walkBy(step);
            }}
          >
            <Icon name="plus" size={16} />
          </button>
        </span>
      )}
    </>
  );
}
