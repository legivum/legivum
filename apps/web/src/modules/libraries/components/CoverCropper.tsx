import { useRef, type KeyboardEvent, type PointerEvent } from "react";
import { useTranslation } from "react-i18next";

import { Icon } from "../../../shared/ui/Icon";
import {
  clampCrop,
  geometry,
  maximumZoom,
  type Crop,
  type CropImage,
} from "./coverCrop";

export function CoverCropper({
  image,
  crop,
  disabled,
  onChange,
}: Readonly<{
  image: CropImage;
  crop: Crop;
  disabled: boolean;
  onChange: (crop: Crop) => void;
}>) {
  const { t } = useTranslation();
  const frame = useRef<HTMLDivElement>(null);
  const pointers = useRef(new Map<number, { x: number; y: number }>());
  const { scale } = geometry(image, crop);
  const update = (next: Partial<Crop>) => {
    onChange(clampCrop(image, { ...crop, ...next }));
  };

  const move = (event: PointerEvent<HTMLDivElement>) => {
    const previous = pointers.current.get(event.pointerId);
    const width = frame.current?.clientWidth ?? 0;
    if (previous === undefined || width === 0 || disabled) return;
    const current = { x: event.clientX, y: event.clientY };
    const [other] = [...pointers.current].filter(
      ([id]) => id !== event.pointerId,
    );
    if (other === undefined) {
      update({
        x: crop.x + (current.x - previous.x) / width,
        y: crop.y + (current.y - previous.y) / width,
      });
    } else {
      // Two fingers pinch to zoom.
      const [, anchor] = other;
      const before = Math.hypot(previous.x - anchor.x, previous.y - anchor.y);
      const after = Math.hypot(current.x - anchor.x, current.y - anchor.y);
      if (before > 0) update({ zoom: (crop.zoom * after) / before });
    }
    pointers.current.set(event.pointerId, current);
  };

  const nudge = (event: KeyboardEvent<HTMLDivElement>) => {
    const step = event.shiftKey ? 0.1 : 0.02;
    const moves: Record<string, Partial<Crop>> = {
      ArrowLeft: { x: crop.x - step },
      ArrowRight: { x: crop.x + step },
      ArrowUp: { y: crop.y - step },
      ArrowDown: { y: crop.y + step },
      "+": { zoom: crop.zoom + 0.1 },
      "=": { zoom: crop.zoom + 0.1 },
      "-": { zoom: crop.zoom - 0.1 },
    };
    const next = moves[event.key];
    if (next === undefined || disabled) return;
    event.preventDefault();
    update(next);
  };

  return (
    <div className="cropper">
      <div
        ref={frame}
        className="cropper__frame"
        role="group"
        aria-label={t("books.cover.cropArea")}
        tabIndex={0}
        style={{ background: crop.fit ? image.background : undefined }}
        onKeyDown={nudge}
        onPointerDown={(event) => {
          event.currentTarget.setPointerCapture(event.pointerId);
          pointers.current.set(event.pointerId, {
            x: event.clientX,
            y: event.clientY,
          });
        }}
        onPointerMove={move}
        onPointerUp={(event) => {
          pointers.current.delete(event.pointerId);
        }}
        onPointerCancel={(event) => {
          pointers.current.delete(event.pointerId);
        }}
      >
        <img
          src={image.url}
          alt=""
          draggable={false}
          style={{
            width: `${String(image.width * scale * 100)}cqi`,
            transform: `translate(-50%, -50%) translate(${String(crop.x * 100)}cqi, ${String(crop.y * 100)}cqi) rotate(${String(crop.rotation)}deg)`,
          }}
        />
      </div>
      <div className="cropper__controls">
        <label className="field">
          <span className="field__label">{t("books.cover.zoom")}</span>
          <input
            type="range"
            min={1}
            max={maximumZoom}
            step={0.01}
            value={crop.zoom}
            disabled={disabled}
            onChange={(event) => {
              update({ zoom: Number(event.target.value) });
            }}
          />
        </label>
        <div className="flex flex-wrap items-center gap-2">
          <div
            className="segmented"
            role="group"
            aria-label={t("books.cover.framing")}
          >
            {[false, true].map((fit) => (
              <button
                key={String(fit)}
                type="button"
                aria-pressed={crop.fit === fit}
                disabled={disabled}
                onClick={() => {
                  update({ fit, zoom: 1, x: 0, y: 0 });
                }}
              >
                {fit ? t("books.cover.fit") : t("books.cover.fill")}
              </button>
            ))}
          </div>
          <button
            type="button"
            className="btn btn--secondary btn--sm"
            disabled={disabled}
            onClick={() => {
              update({
                rotation: ((crop.rotation + 90) % 360) as Crop["rotation"],
                x: 0,
                y: 0,
              });
            }}
          >
            <Icon name="restore" />
            {t("books.cover.rotate")}
          </button>
        </div>
      </div>
    </div>
  );
}
