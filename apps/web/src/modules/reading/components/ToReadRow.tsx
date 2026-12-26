import type { CSSProperties, PointerEvent } from "react";
import { useTranslation } from "react-i18next";
import { Link } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { BookCover } from "../../../shared/ui/BookCover";
import { Icon } from "../../../shared/ui/Icon";
import {
  Menu,
  MenuItem,
  MenuLink,
  MenuSeparator,
} from "../../../shared/ui/Menu";
import { PrivateBookCover } from "../../media";
import type { ToReadEntry, ToReadMatch } from "../api/toReadApi";

export type ToReadRowActions = Readonly<{
  onStart: (entry: ToReadEntry) => void;
  onEditNote: (entry: ToReadEntry) => void;
  onMove: (from: number, to: number) => void;
  onRemove: (entry: ToReadEntry, index: number) => void;
  onConnect: (entry: ToReadEntry, match: ToReadMatch) => void;
  onDecline: (entry: ToReadEntry, match: ToReadMatch) => void;
}>;

export function ToReadRow({
  client,
  entry,
  index,
  last,
  style,
  held,
  onHold,
  actions,
}: Readonly<{
  client: LegivumApiClient;
  entry: ToReadEntry;
  index: number;
  last: number;
  style: CSSProperties | undefined;
  held: boolean;
  onHold: (event: PointerEvent<HTMLElement>, index: number) => void;
  actions: ToReadRowActions;
}>) {
  const { t } = useTranslation();
  const { book, reading, match } = entry;
  return (
    <li
      className={held ? "to-read__item to-read__item--held" : "to-read__item"}
      style={style}
      data-entry={entry.id}
    >
      <div className="item-row item-row--link to-read__row">
        {/* A pointer shortcut only: the menu moves a book by keyboard. */}
        <span
          className="to-read__handle"
          aria-hidden
          title={t("toRead.drag")}
          onPointerDown={(event) => {
            onHold(event, index);
          }}
        >
          <Icon name="grip" />
        </span>
        <span className="item-row__thumb">
          <BookCover
            seed={entry.title}
            design={book?.coverDesign}
            title={entry.title}
            mark={reading === null ? null : "reading"}
          >
            {book === null ? null : (
              <PrivateBookCover
                client={client}
                libraryId={book.libraryId}
                catalogEntryId={book.catalogEntryId}
                refreshVersion={0}
                offline={false}
                known={{ present: book.hasCover, revision: book.coverRevision }}
              />
            )}
          </BookCover>
        </span>
        <div className="min-w-0">
          <h3 className="item-row__title">
            {book === null ? (
              entry.title
            ) : (
              <Link to={`/libraries/${book.libraryId}/copies/${book.copyId}`}>
                {entry.title}
              </Link>
            )}
          </h3>
          {entry.author === null ? null : (
            <p className="item-row__meta">{entry.author}</p>
          )}
          {reading === null && (book !== null || match !== null) ? null : (
            <p className="item-row__meta">
              {reading !== null ? (
                <span className="marker marker--brand">
                  {t(`reading.status.${reading.status}`)}
                </span>
              ) : (
                <span className="marker">{t("toRead.notOwned")}</span>
              )}
            </p>
          )}
          {entry.note === null ? null : (
            <p className="to-read__note">{entry.note}</p>
          )}
        </div>
        <span className="item-row__end">
          <Menu label={t("ui.bookActions", { title: entry.title })}>
            {reading !== null ? (
              <MenuLink icon="bookmark" to={`/reading/${reading.readingId}`}>
                {t("reading.start.open")}
              </MenuLink>
            ) : book !== null ? (
              <MenuItem
                icon="bookmark"
                onSelect={() => {
                  actions.onStart(entry);
                }}
              >
                {t("reading.start.read")}
              </MenuItem>
            ) : null}
            <MenuItem
              icon="pencil"
              onSelect={() => {
                actions.onEditNote(entry);
              }}
            >
              {entry.note === null
                ? t("toRead.note.add")
                : t("toRead.note.edit")}
            </MenuItem>
            {last === 0 ? null : (
              <>
                <MenuSeparator />
                <MoveItem icon="toTop" from={index} to={0} actions={actions}>
                  {t("toRead.move.top")}
                </MoveItem>
                <MoveItem
                  icon="arrowUp"
                  from={index}
                  to={Math.max(0, index - 1)}
                  actions={actions}
                >
                  {t("toRead.move.up")}
                </MoveItem>
                <MoveItem
                  icon="arrowDown"
                  from={index}
                  to={Math.min(last, index + 1)}
                  actions={actions}
                >
                  {t("toRead.move.down")}
                </MoveItem>
                <MoveItem
                  icon="toBottom"
                  from={index}
                  to={last}
                  actions={actions}
                >
                  {t("toRead.move.bottom")}
                </MoveItem>
              </>
            )}
            <MenuSeparator />
            <MenuItem
              icon="minus"
              onSelect={() => {
                actions.onRemove(entry, index);
              }}
            >
              {t("toRead.remove")}
            </MenuItem>
          </Menu>
        </span>
      </div>
      {match === null ? null : (
        <MatchOffer entry={entry} match={match} actions={actions} />
      )}
    </li>
  );
}

function MoveItem({
  icon,
  from,
  to,
  actions,
  children,
}: Readonly<{
  icon: "toTop" | "arrowUp" | "arrowDown" | "toBottom";
  from: number;
  to: number;
  actions: ToReadRowActions;
  children: string;
}>) {
  return (
    <MenuItem
      icon={icon}
      disabled={from === to}
      onSelect={() => {
        actions.onMove(from, to);
      }}
    >
      {children}
    </MenuItem>
  );
}

// A book with this title has come into a library since. The reader says whether
// it is the one; nothing is connected on a guess.
function MatchOffer({
  entry,
  match,
  actions,
}: Readonly<{
  entry: ToReadEntry;
  match: ToReadMatch;
  actions: ToReadRowActions;
}>) {
  const { t } = useTranslation();
  const authors = match.authors.join(", ");
  return (
    <div className="notice notice--success to-read__match">
      <p>{t("toRead.match.title", { library: match.libraryName })}</p>
      <p>
        <Link to={`/libraries/${match.libraryId}/copies/${match.copyId}`}>
          {authors === "" ? match.title : `${match.title}, ${authors}`}
        </Link>
      </p>
      <div className="row mt-1">
        <button
          type="button"
          className="btn btn--secondary btn--sm"
          onClick={() => {
            actions.onConnect(entry, match);
          }}
        >
          {t("toRead.match.connect")}
        </button>
        <button
          type="button"
          className="btn btn--ghost btn--sm"
          onClick={() => {
            actions.onDecline(entry, match);
          }}
        >
          {t("toRead.match.decline")}
        </button>
      </div>
    </div>
  );
}
