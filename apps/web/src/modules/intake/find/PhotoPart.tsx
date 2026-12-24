import { useCallback } from "react";
import { useTranslation } from "react-i18next";

import { Icon } from "../../../shared/ui/Icon";
import type { BookSide } from "../../media";

const texts = {
  front: {
    add: "intake.find.photograph",
    again: "intake.find.again",
    alt: "intake.find.photoAlt",
    clear: "intake.find.spine.clear",
  },
  spine: {
    add: "intake.find.spine.add",
    again: "intake.find.spine.again",
    alt: "intake.find.spine.alt",
    clear: "intake.find.spine.clear",
  },
} as const;

/** One of the reader's own photos of a book: taken, replaced or left out. */
export function PhotoPart({
  side,
  photo,
  disabled,
  hint,
  onOpen,
  onClear,
}: Readonly<{
  side: BookSide;
  photo: Blob | null;
  disabled: boolean;
  hint?: string;
  onOpen: () => void;
  onClear: () => void;
}>) {
  const { t } = useTranslation();
  const text = texts[side];
  return (
    <div className="flex items-center gap-3">
      {photo === null ? null : (
        <PhotoImage
          photo={photo}
          alt={t(text.alt)}
          className="h-24 max-w-16 flex-none rounded-sm shadow-sm"
        />
      )}
      <div className="grid gap-1.5">
        <button
          type="button"
          className="btn btn--secondary justify-self-start"
          disabled={disabled}
          onClick={onOpen}
        >
          <Icon name="camera" />
          {t(photo === null ? text.add : text.again)}
        </button>
        {photo !== null ? (
          <button
            type="button"
            className="link t-small justify-self-start"
            disabled={disabled}
            onClick={onClear}
          >
            {t(text.clear)}
          </button>
        ) : hint === undefined ? null : (
          <p className="field__hint m-0">{hint}</p>
        )}
      </div>
    </div>
  );
}

function PhotoImage({
  photo,
  alt,
  className,
}: Readonly<{ photo: Blob; alt: string; className: string }>) {
  const show = useCallback(
    (image: HTMLImageElement | null) => {
      if (image === null) return;
      const url = URL.createObjectURL(photo);
      image.src = url;
      return () => {
        URL.revokeObjectURL(url);
      };
    },
    [photo],
  );
  return <img ref={show} alt={alt} className={className} />;
}
