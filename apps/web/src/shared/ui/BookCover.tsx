import type { ReactNode } from "react";
import { useTranslation } from "react-i18next";

import { coverClass } from "./bookCloth";
import { Icon } from "./Icon";

export type BookFormat = "Print" | "EBook" | "Audiobook";
export type ReadingMark = "reading" | "read" | null;

function titleSizeClass(title: string): string {
  const longestWord = Math.max(
    ...title.split(/\s+/u).map((word) => Array.from(word).length),
  );
  if (longestWord > 12 || title.length > 48) return " cover__title--longer";
  if (longestWord > 9 || title.length > 28) return " cover__title--long";
  return "";
}

// A cover-shaped surface: the generated cloth binding with title and author,
// optionally overlaid by a real cover image passed as `children`. Its text is
// decorative; the surrounding card names the book.
export function BookCover({
  seed,
  design,
  title,
  author,
  format,
  mark,
  children,
  className,
}: Readonly<{
  seed: string;
  // A chosen generated design ("style:colour"); the seed decides otherwise.
  design?: string | null | undefined;
  title: string;
  author?: string | undefined;
  format?: BookFormat | (string & {}) | undefined;
  mark?: ReadingMark | undefined;
  children?: ReactNode | undefined;
  className?: string | undefined;
}>) {
  const { t } = useTranslation();
  return (
    <div
      className={`cover ${coverClass(seed, design)}${className === undefined ? "" : ` ${className}`}`}
      data-book-cover
    >
      {/* The binding's lettering is drawn from data attributes so it neither
          duplicates the book's name for find-in-page nor for assistive tech. */}
      <div className="cover__frame" aria-hidden>
        <span
          className={`cover__title${titleSizeClass(title)}`}
          data-text={title}
        />
        {author === undefined ? null : (
          <span className="cover__author" data-text={author} />
        )}
      </div>
      {children}
      {mark === "reading" ? (
        <span
          className="cover__ribbon"
          role="img"
          aria-label={t("ui.mark.reading")}
        />
      ) : null}
      {mark === "read" ? (
        <span className="cover__seal" role="img" aria-label={t("ui.mark.read")}>
          <Icon name="check" />
        </span>
      ) : null}
      {format === "EBook" || format === "Audiobook" ? (
        <span
          className="cover__format"
          role="img"
          aria-label={
            format === "EBook"
              ? t("books.formats.ebook")
              : t("books.formats.audiobook")
          }
        >
          <Icon name={format === "EBook" ? "tablet" : "headphones"} />
        </span>
      ) : null}
    </div>
  );
}
