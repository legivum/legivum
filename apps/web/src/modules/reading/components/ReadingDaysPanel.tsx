import { useCallback, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { Icon } from "../../../shared/ui/Icon";
import { Menu, MenuItem } from "../../../shared/ui/Menu";
import {
  listReadingSessions,
  moveReadingSession,
  type ReadingSession,
} from "../api/readingApi";
import { durationText } from "../state/durationText";
import { deviceTimeZone, wallClock } from "../state/sessionTime";
import { ReadingSessionDialog } from "./ReadingSessionDialog";

const PAGE_SIZE = 50;

// One book's sessions by the day they started, newest first.
export function ReadingDaysPanel({
  client,
  readingId,
  locale,
  refreshKey,
}: Readonly<{
  client: LegivumApiClient;
  readingId: string;
  locale: string;
  refreshKey: number;
}>) {
  const { t } = useTranslation();
  const [state, setState] = useState<"loading" | "ready" | "error">("loading");
  const [sessions, setSessions] = useState<readonly ReadingSession[]>([]);
  // Deleted here and still offered back in their old place.
  const [deleted, setDeleted] = useState<readonly ReadingSession[]>([]);
  const [cursor, setCursor] = useState<string | null>(null);
  const [editing, setEditing] = useState<ReadingSession | "new" | null>(null);
  const [pendingId, setPendingId] = useState<string | null>(null);
  const [message, setMessage] = useState<
    "overlap" | "conflict" | "error" | null
  >(null);
  // The row changes under the reader's hands; focus follows it.
  const focusRow = useRef<string | null>(null);

  const load = useCallback(
    async (after?: string) => {
      const outcome = await listReadingSessions(client, readingId, {
        limit: PAGE_SIZE,
        cursor: after,
      });
      if (outcome.kind !== "ok") {
        if (after === undefined) setState("error");
        else setMessage("error");
        return;
      }
      setSessions((current) =>
        after === undefined
          ? outcome.items
          : [
              ...current,
              ...outcome.items.filter(
                (item) => !current.some((known) => known.id === item.id),
              ),
            ],
      );
      setCursor(outcome.nextCursor);
      setState("ready");
    },
    [client, readingId],
  );

  useEffect(() => {
    queueMicrotask(() => void load());
  }, [load, refreshKey]);

  useEffect(() => {
    if (focusRow.current === null) return;
    const row = document.getElementById(focusRow.current);
    (row?.querySelector<HTMLElement>("button") ?? row)?.focus();
    focusRow.current = null;
  }, [sessions, deleted]);

  const keep = (session: ReadingSession) => {
    setSessions((current) => [
      ...current.filter((known) => known.id !== session.id),
      session,
    ]);
    setMessage(session.overlapsAnother === true ? "overlap" : null);
  };

  const move = async (session: ReadingSession, action: "trash" | "restore") => {
    setPendingId(session.id);
    setMessage(null);
    const outcome = await moveReadingSession(
      client,
      session.id,
      session.revision,
      action,
    );
    setPendingId(null);
    const without = (list: readonly ReadingSession[]) =>
      list.filter((known) => known.id !== session.id);
    if (outcome.kind === "ok") {
      focusRow.current = rowId(session.id);
      if (action === "trash") {
        setSessions(without);
        setDeleted((current) => [...current, outcome.session]);
      } else {
        setDeleted(without);
        keep(outcome.session);
      }
    } else if (outcome.kind === "conflict") {
      setDeleted(without);
      await load();
      setMessage("conflict");
    } else {
      setMessage("error");
    }
  };

  const days = groupByDay([
    ...sessions.map((session) => ({ session, isDeleted: false })),
    ...deleted.map((session) => ({ session, isDeleted: true })),
  ]);

  return (
    <section aria-labelledby="reading-days-title">
      <div className="section__head">
        <h2 id="reading-days-title" className="t-h2">
          {t("reading.days.title")}
        </h2>
        <button
          type="button"
          className="btn btn--primary btn--sm"
          onClick={() => {
            setEditing("new");
          }}
        >
          <Icon name="plus" />
          {t("reading.days.add")}
        </button>
      </div>
      <div role="status">
        {message === null ? null : (
          <p className="notice mb-4">{t(`reading.days.${message}`)}</p>
        )}
      </div>
      {state === "loading" ? (
        <p role="status" className="status-text">
          {t("reading.days.loading")}
        </p>
      ) : state === "error" ? (
        <div className="notice notice--error">
          <p>{t("reading.days.loadError")}</p>
          <button
            type="button"
            className="link justify-self-start"
            onClick={() => void load()}
          >
            {t("reading.retry")}
          </button>
        </div>
      ) : days.length === 0 ? (
        <div className="empty">
          <h3 className="t-h3">{t("reading.days.empty")}</h3>
          <p>{t("reading.days.emptyDescription")}</p>
        </div>
      ) : (
        <ol className="grid gap-6">
          {days.map(({ day, entries }, index) => (
            <li key={day}>
              <div className="flex items-baseline justify-between gap-3 pb-2">
                <h3 className="t-h3">{formatDay(day, locale)}</h3>
                {/* The oldest day may continue on the next page. */}
                {cursor !== null && index === days.length - 1 ? null : (
                  <DayTotal entries={entries} />
                )}
              </div>
              <ul className="item-list">
                {entries.map(({ session, isDeleted }) => {
                  const time = formatInterval(
                    session,
                    locale,
                    t("reading.days.nextDay"),
                  );
                  return (
                    <li key={session.id} id={rowId(session.id)} tabIndex={-1}>
                      {isDeleted ? (
                        <div className="flex min-h-14 items-center justify-between gap-3 py-2">
                          <span className="status-text">
                            {t("reading.days.deleted", { time })}
                          </span>
                          <button
                            type="button"
                            disabled={pendingId === session.id}
                            className="btn btn--secondary btn--sm"
                            onClick={() => void move(session, "restore")}
                          >
                            {t("reading.days.undo")}
                          </button>
                        </div>
                      ) : (
                        <div className="flex min-h-14 items-start justify-between gap-3 py-2">
                          <div className="min-w-0 self-center">
                            <p className="m-0">
                              <span className="font-semibold tabular-nums">
                                {time}
                              </span>{" "}
                              <span className="ml-1 text-sm text-muted">
                                {durationText(
                                  t,
                                  Number(session.durationSeconds ?? 0),
                                )}
                              </span>
                            </p>
                            {session.timeZoneId === deviceTimeZone() ? null : (
                              <p className="m-0 text-sm text-muted">
                                {session.timeZoneId}
                              </p>
                            )}
                            {session.note === null ? null : (
                              <p className="mt-1 mb-0 whitespace-pre-wrap text-sm leading-6 wrap-break-word">
                                {session.note}
                              </p>
                            )}
                          </div>
                          <div className="flex-none">
                            <Menu label={t("reading.days.actions", { time })}>
                              <MenuItem
                                icon="pencil"
                                onSelect={() => {
                                  setEditing(session);
                                }}
                              >
                                {t("reading.days.editItem")}
                              </MenuItem>
                              <MenuItem
                                icon="archive"
                                danger
                                disabled={pendingId === session.id}
                                onSelect={() => void move(session, "trash")}
                              >
                                {t("reading.days.delete")}
                              </MenuItem>
                            </Menu>
                          </div>
                        </div>
                      )}
                    </li>
                  );
                })}
              </ul>
            </li>
          ))}
        </ol>
      )}
      {cursor === null || state !== "ready" ? null : (
        <button
          type="button"
          className="btn btn--secondary mt-4"
          onClick={() => void load(cursor)}
        >
          {t("reading.loadMore")}
        </button>
      )}
      {editing === null ? null : (
        <ReadingSessionDialog
          client={client}
          readingId={readingId}
          session={editing === "new" ? null : editing}
          onClose={() => {
            setEditing(null);
          }}
          onSaved={(session) => {
            setEditing(null);
            keep(session);
          }}
          onConflict={() => void load()}
        />
      )}
    </section>
  );
}

interface DayEntry {
  readonly session: ReadingSession;
  readonly isDeleted: boolean;
}

function DayTotal({ entries }: Readonly<{ entries: readonly DayEntry[] }>) {
  const { t } = useTranslation();
  const kept = entries.filter((entry) => !entry.isDeleted);
  if (kept.length < 2) return null;
  const seconds = kept.reduce(
    (total, { session }) => total + Number(session.durationSeconds ?? 0),
    0,
  );
  return <span className="text-sm text-muted">{durationText(t, seconds)}</span>;
}

function groupByDay(entries: readonly DayEntry[]) {
  const newestFirst = [...entries].sort(
    (left, right) =>
      Date.parse(right.session.startedAt) - Date.parse(left.session.startedAt),
  );
  const days = new Map<string, DayEntry[]>();
  for (const entry of newestFirst) {
    const { day } = wallClock(
      new Date(entry.session.startedAt),
      entry.session.timeZoneId,
    );
    days.set(day, [...(days.get(day) ?? []), entry]);
  }
  return [...days].map(([day, grouped]) => ({ day, entries: grouped }));
}

function rowId(sessionId: string): string {
  return `reading-session-${sessionId}`;
}

function formatDay(day: string, locale: string): string {
  return new Intl.DateTimeFormat(locale, {
    dateStyle: "full",
    timeZone: "UTC",
  }).format(new Date(`${day}T00:00:00Z`));
}

function formatInterval(
  session: ReadingSession,
  locale: string,
  nextDay: string,
): string {
  const start = new Date(session.startedAt);
  const end = new Date(session.endedAt ?? session.startedAt);
  const formatter = new Intl.DateTimeFormat(locale, {
    timeStyle: "short",
    timeZone: session.timeZoneId,
  });
  const crossesMidnight =
    wallClock(start, session.timeZoneId).day !==
    wallClock(end, session.timeZoneId).day;
  return `${formatter.format(start)} – ${formatter.format(end)}${crossesMidnight ? ` (${nextDay})` : ""}`;
}
