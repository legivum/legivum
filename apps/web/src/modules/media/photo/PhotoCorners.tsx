import {
  useRef,
  useState,
  type CSSProperties,
  type KeyboardEvent,
} from "react";
import { useTranslation } from "react-i18next";

import { Icon } from "../../../shared/ui/Icon";
import {
  isConvex,
  turnPhoto,
  wholePhoto,
  type Corners,
  type Point,
} from "./corners";
import { findCorners, type CornerPhoto } from "./findCorners";
import { PhotoLooks } from "./PhotoLooks";

const names = ["topLeft", "topRight", "bottomRight", "bottomLeft"] as const;

// Shows the photo with a handle on each corner of the book. The corners are
// free of each other, because no photo is taken quite straight.
export function PhotoCorners({
  value,
  disabled,
  onChange,
}: Readonly<{
  value: CornerPhoto;
  disabled: boolean;
  /** The owner releases the photo's URL when it is replaced. */
  onChange: (next: CornerPhoto) => void;
}>) {
  const { t } = useTranslation();
  const area = useRef<HTMLDivElement>(null);
  // Where on the handle the finger took hold, so the corner does not jump.
  const grip = useRef<Point>({ x: 0, y: 0 });
  const [held, setHeld] = useState<number | null>(null);
  const { photo, corners, side } = value;
  const { width, height } = photo.canvas;

  const move = (index: number, to: Point) => {
    const next = corners.map((corner, other) =>
      other === index
        ? {
            x: Math.min(width, Math.max(0, to.x)),
            y: Math.min(height, Math.max(0, to.y)),
          }
        : corner,
    ) as unknown as Corners;
    if (isConvex(next)) onChange({ ...value, corners: next, onBook: true });
  };

  const turn = () => {
    const turned = turnPhoto(photo);
    onChange({
      ...value,
      photo: turned,
      ...findCorners(turned, side),
    });
  };

  const pointAt = (
    event: Readonly<{ clientX: number; clientY: number }>,
  ): Point | null => {
    const box = area.current?.getBoundingClientRect();
    return box === undefined || box.width === 0
      ? null
      : {
          x: ((event.clientX - box.left) / box.width) * width,
          y: ((event.clientY - box.top) / box.height) * height,
        };
  };

  const nudge = (event: KeyboardEvent, index: number, corner: Point) => {
    const step = (Math.max(width, height) / 100) * (event.shiftKey ? 5 : 0.5);
    const by = {
      ArrowLeft: [-step, 0],
      ArrowRight: [step, 0],
      ArrowUp: [0, -step],
      ArrowDown: [0, step],
    }[event.key];
    if (by === undefined || disabled) return;
    event.preventDefault();
    move(index, { x: corner.x + (by[0] ?? 0), y: corner.y + (by[1] ?? 0) });
  };

  const outline = corners
    .map(({ x, y }) => `${String(x)},${String(y)}`)
    .join(" ");
  const shown = held === null ? undefined : corners[held as 0 | 1 | 2 | 3];

  return (
    <div className="corners">
      <div
        ref={area}
        className="corners__photo"
        style={{ "--ratio": width / height } as CSSProperties}
        role="presentation"
        // Dragging is not possible for everyone: a tap brings the nearest
        // corner.
        onClick={(event) => {
          if (event.target instanceof HTMLButtonElement || disabled) return;
          const point = pointAt(event);
          if (point === null) return;
          const away = corners.map(({ x, y }) =>
            Math.hypot(x - point.x, y - point.y),
          );
          move(away.indexOf(Math.min(...away)), point);
        }}
      >
        <img src={photo.url} alt="" draggable={false} />
        <svg
          viewBox={`0 0 ${String(width)} ${String(height)}`}
          preserveAspectRatio="none"
          aria-hidden
        >
          <path
            d={`M0 0H${String(width)}V${String(height)}H0ZM${outline.replaceAll(" ", "L")}Z`}
          />
          <polygon points={outline} />
        </svg>
        {corners.map((corner, index) => (
          <button
            key={names[index]}
            type="button"
            className={`corners__handle corners__handle--${index % 3 === 0 ? "left" : "right"}`}
            aria-label={t(`photo.${names[index] ?? "topLeft"}`)}
            disabled={disabled}
            style={percent(corner, width, height)}
            onKeyDown={(event) => {
              nudge(event, index, corner);
            }}
            onPointerDown={(event) => {
              const point = pointAt(event);
              if (point === null) return;
              event.currentTarget.setPointerCapture(event.pointerId);
              grip.current = { x: corner.x - point.x, y: corner.y - point.y };
              setHeld(index);
            }}
            onPointerMove={(event) => {
              const point = held === index ? pointAt(event) : null;
              if (point !== null)
                move(index, {
                  x: point.x + grip.current.x,
                  y: point.y + grip.current.y,
                });
            }}
            onLostPointerCapture={() => {
              setHeld(null);
            }}
          />
        ))}
        {/* The finger hides the corner it moves, so it is shown enlarged. */}
        {shown === undefined ? null : (
          <span
            aria-hidden
            className={`corners__loupe${shown.x < width / 2 ? " corners__loupe--right" : ""}`}
          >
            <img
              src={photo.url}
              alt=""
              style={{
                transform: `translate(${String((-shown.x / width) * 100)}%, ${String((-shown.y / height) * 100)}%)`,
              }}
            />
          </span>
        )}
      </div>
      <p className="field__hint m-0 text-center">{t("photo.hint")}</p>
      <div className="flex flex-wrap justify-center gap-2">
        <button
          type="button"
          className="btn btn--ghost btn--sm"
          disabled={disabled}
          onClick={() => {
            turn();
          }}
        >
          <Icon name="restore" />
          {t("books.cover.rotate")}
        </button>
        <button
          type="button"
          className="btn btn--ghost btn--sm"
          disabled={disabled}
          onClick={() => {
            onChange({ ...value, corners: wholePhoto(photo), onBook: false });
          }}
        >
          {t("photo.whole")}
        </button>
      </div>
      <PhotoLooks
        value={value}
        // Drawn once the corner is let go.
        waiting={held !== null}
        disabled={disabled}
        onChange={onChange}
      />
    </div>
  );
}

function percent(corner: Point, width: number, height: number): CSSProperties {
  return {
    left: `${String((corner.x / width) * 100)}%`,
    top: `${String((corner.y / height) * 100)}%`,
  };
}
