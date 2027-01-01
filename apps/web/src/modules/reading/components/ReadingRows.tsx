import { useEffect, useState } from "react";
import type { TFunction } from "i18next";
import { useTranslation } from "react-i18next";
import { Link } from "react-router";

import { PartFailure } from "../../../offline";
import { useServerLayer } from "../../../local/layer/serverLayerContext";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { BookCover } from "../../../shared/ui/BookCover";
import { Icon } from "../../../shared/ui/Icon";
import { PrivateBookCover } from "../../media";
import {
  listReadings,
  type ReadingAttempt,
  type ReadingListItem,
} from "../api/readingApi";
import { RatingMark } from "./StarRating";

export function ReadingRows({
  client,
  items,
}: Readonly<{ client: LegivumApiClient; items: readonly ReadingListItem[] }>) {
  return (
    <ul className="item-list">
      {items.map((item) => (
        <ReadingRow key={item.id} client={client} item={item} />
      ))}
    </ul>
  );
}

function ReadingRow({
  client,
  item,
}: Readonly<{ client: LegivumApiClient; item: ReadingListItem }>) {
  const { t, i18n } = useTranslation();
  const attempt = item.currentAttempt;
  const progress = attempt === null ? null : formatProgress(attempt, t);
  const date =
    attempt === null
      ? finishDate(item, i18n.language)
      : new Intl.DateTimeFormat(i18n.language, { dateStyle: "medium" }).format(
          new Date(item.activityAt),
        );
  const readingPath = `/reading/${item.id}`;
  // The title opens the book when one of the reader's libraries still holds
  // it; the reading's own page (progress and history) stays one tap away.
  const book = item.book ?? null;
  const recordLabel =
    attempt === null ? t("reading.row.history") : t("reading.row.progress");
  return (
    <li>
      <div className="item-row item-row--link">
        <span className="item-row__thumb">
          <BookCover
            seed={item.title}
            design={book?.coverDesign}
            title={item.title}
            mark={attempt === null ? "read" : null}
          >
            {book === null ? null : (
              <PrivateBookCover
                client={client}
                libraryId={book.libraryId}
                catalogEntryId={book.catalogEntryId}
                refreshVersion={0}
                offline={false}
              />
            )}
          </BookCover>
        </span>
        <div className="min-w-0">
          <h3 className="item-row__title">
            <Link
              to={
                book === null
                  ? readingPath
                  : `/libraries/${book.libraryId}/copies/${book.copyId}`
              }
              state={{ readingId: item.id }}
            >
              {item.title}
            </Link>
          </h3>
          <p className="item-row__meta flex flex-wrap items-center gap-x-2 gap-y-1">
            <span
              className={
                attempt?.status === "Reading"
                  ? "marker marker--brand"
                  : "marker"
              }
            >
              {attempt === null
                ? t("reading.history.completed")
                : t(`reading.status.${attempt.status}`)}
            </span>
            {progress === null || progress === "" ? null : (
              <span className="font-semibold text-ink">{progress}</span>
            )}
            {attempt !== null || item.rating == null ? null : (
              <RatingMark stars={Number(item.rating.stars)} />
            )}
            {date === null ? null : <span>{date}</span>}
          </p>
        </div>
        {book === null ? (
          <span className="item-row__end text-muted" aria-hidden>
            <Icon name="chevronRight" />
          </span>
        ) : (
          <span className="item-row__end">
            <Link
              to={readingPath}
              className="btn btn--secondary btn--sm"
              aria-label={`${recordLabel}: ${item.title}`}
            >
              {recordLabel}
            </Link>
          </span>
        )}
      </div>
    </li>
  );
}

// A book that was finished long ago may have been recorded today. Without a
// known date there is none to show.
function finishDate(
  { finishedOn, finishedYear }: Partial<ReadingListItem>,
  locale: string,
): string | null {
  if (finishedOn == null) return finishedYear?.toString() ?? null;
  return new Intl.DateTimeFormat(locale, {
    dateStyle: "medium",
    timeZone: "UTC",
  }).format(new Date(`${finishedOn}T00:00:00Z`));
}

function formatProgress(attempt: ReadingAttempt, t: TFunction): string {
  const progress = attempt.latestProgress;
  if (progress === null) return "";
  return t(`reading.units.value.${progress.unit}`, { value: progress.value });
}

// The readings in progress, for the home screen.
export function ContinueReading({
  client,
}: Readonly<{ client: LegivumApiClient }>) {
  const { t } = useTranslation();
  const { decisions } = useServerLayer();
  const [items, setItems] = useState<readonly ReadingListItem[] | null>(null);
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    let active = true;
    const load = () => {
      void listReadings(client).then((outcome) => {
        if (!active) return;
        setFailed(outcome.kind !== "ok");
        if (outcome.kind === "ok")
          setItems(
            outcome.items
              .filter((item) => item.currentAttempt !== null)
              .slice(0, 4),
          );
      });
    };
    load();
    window.addEventListener("online", load);
    return () => {
      active = false;
      window.removeEventListener("online", load);
    };
  }, [client, decisions]);

  if (failed) {
    return <PartFailure text={t("reading.error.description")} />;
  }
  if (items === null) {
    return (
      <p role="status" className="status-text">
        {t("reading.loading")}
      </p>
    );
  }
  if (items.length === 0) {
    return (
      <div className="empty">
        <h3 className="t-h3">{t("home.continueEmptyTitle")}</h3>
        <p>{t("home.continueEmpty")}</p>
        <Link to="/libraries" className="btn btn--secondary mt-2">
          {t("reading.empty.openLibraries")}
        </Link>
      </div>
    );
  }
  return <ReadingRows client={client} items={items} />;
}
