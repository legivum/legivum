import { useEffect, useRef } from "react";
import { useTranslation } from "react-i18next";

import { chooseLook, previewPhoto, type CornerPhoto } from "./findCorners";

const TALL = 240;

/** The straightened book with and without the light corrected, to pick from. */
export function PhotoLooks({
  value,
  waiting,
  disabled,
  onChange,
}: Readonly<{
  value: CornerPhoto;
  waiting: boolean;
  disabled: boolean;
  onChange: (next: CornerPhoto) => void;
}>) {
  const { t } = useTranslation();
  const { photo, corners, side, onBook, light } = value;
  const corrected = useRef<HTMLCanvasElement>(null);
  const original = useRef<HTMLCanvasElement>(null);
  useEffect(() => {
    if (waiting) return;
    const pictures = previewPhoto(
      { photo, corners, side, onBook, light },
      TALL,
    );
    show(corrected.current, pictures.corrected);
    show(original.current, pictures.original);
  }, [photo, corners, side, onBook, light, waiting]);
  return (
    <div className="photo-looks" role="group" aria-label={t("photo.looks")}>
      {[true, false].map((choice) => (
        <button
          key={String(choice)}
          type="button"
          className="photo-looks__choice"
          aria-pressed={value.corrected === choice}
          disabled={disabled}
          onClick={() => {
            onChange(chooseLook(value, choice));
          }}
        >
          <canvas ref={choice ? corrected : original} aria-hidden />
          {t(choice ? "photo.corrected" : "photo.original")}
        </button>
      ))}
    </div>
  );
}

function show(canvas: HTMLCanvasElement | null, picture: HTMLCanvasElement) {
  if (canvas === null) return;
  canvas.width = picture.width;
  canvas.height = picture.height;
  canvas.getContext("2d")?.drawImage(picture, 0, 0);
}
