import { useCallback, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import { useServerLayer } from "../../../local/layer/serverLayerContext";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { useToast } from "../../../shared/ui/toastContext";
import {
  connectToReadEntry,
  declineToReadMatch,
  getToReadList,
  moveToReadEntry,
  type ToReadChangeOutcome,
  type ToReadEntry,
} from "../api/toReadApi";
import { moveItem } from "../state/listOrder";
import { useStartReading } from "../state/startReading";
import { announceToReadChange, onToReadChange } from "../state/toReadChanges";
import { useDragOrder } from "../state/useDragOrder";
import { useToReadActions } from "../state/useToReadActions";
import { AddWantedBookDialog, ToReadNoteDialog } from "./ToReadDialogs";
import { ToReadRow, type ToReadRowActions } from "./ToReadRow";

/** The rows shown at first, so the rest of the page stays within reach. */
const SHOWN_AT_FIRST = 5;
/** How many more each time: a list can hold thousands. */
const SHOWN_MORE = 100;

/** The next step that includes the row at this index. */
function showingMore(index: number): number {
  return (Math.floor(index / SHOWN_MORE) + 1) * SHOWN_MORE;
}

// The reader's list of books to read, in the order they chose.
export function ToReadSection({
  client,
  onReadingStarted,
}: Readonly<{ client: LegivumApiClient; onReadingStarted: () => void }>) {
  const { t } = useTranslation();
  const notify = useToast();
  const { decisions } = useServerLayer();
  const startReading = useStartReading(client);
  const { remove, fail } = useToReadActions(client);
  const [entries, setEntries] = useState<readonly ToReadEntry[] | null>(null);
  const [failed, setFailed] = useState(false);
  const [visible, setVisible] = useState(SHOWN_AT_FIRST);
  const [dialog, setDialog] = useState<"add" | ToReadEntry | null>(null);
  const [announcement, setAnnouncement] = useState("");
  const section = useRef<HTMLElement>(null);
  const list = useRef<HTMLOListElement>(null);
  const revision = useRef<number | string>(0);
  const requested = useRef(0);
  // Moves are sent one after another: each needs the revision the one before
  // it produced.
  const moves = useRef<Promise<void>>(Promise.resolve());
  const waiting = useRef(0);
  const focusNext = useRef<string | null>(null);

  const load = useCallback(async () => {
    const version = ++requested.current;
    const answer = await getToReadList(client);
    // A move made meanwhile is newer than this answer; it reads again itself.
    if (version !== requested.current || waiting.current > 0) return;
    setFailed(answer === null);
    if (answer === null) return;
    revision.current = answer.revision;
    setEntries(answer.items);
  }, [client]);

  useEffect(() => {
    queueMicrotask(() => void load());
    const unsubscribe = onToReadChange(() => void load());
    return () => {
      requested.current += 1;
      unsubscribe();
    };
  }, [decisions, load]);

  // A row that moved or went away took the focus with it.
  useEffect(() => {
    const target = focusNext.current;
    if (target === null) return;
    focusNext.current = null;
    const row = section.current?.querySelector(`[data-entry="${target}"]`);
    (row ?? section.current)
      ?.querySelector<HTMLElement>('button[aria-haspopup="menu"], button')
      ?.focus();
  }, [entries]);

  const move = useCallback(
    (from: number, to: number) => {
      const current = entries ?? [];
      const moved = current[from];
      if (moved === undefined || from === to) return;
      const next = moveItem(current, from, to);
      const after = next[to - 1]?.id ?? null;
      setEntries(next);
      setVisible((shown) => (to < shown ? shown : showingMore(to)));
      setAnnouncement(
        t("toRead.move.done", { title: moved.title, position: to + 1 }),
      );
      waiting.current += 1;
      moves.current = moves.current.then(async () => {
        const outcome = await moveToReadEntry(
          client,
          moved.id,
          revision.current,
          after,
        );
        waiting.current -= 1;
        if (outcome.kind === "ok") {
          revision.current = outcome.listRevision;
          return;
        }
        fail(outcome.kind);
        await load();
      });
    },
    [client, entries, fail, load, t],
  );
  const drag = useDragOrder(list, move);

  const settle = async (
    entry: ToReadEntry,
    change: Promise<ToReadChangeOutcome>,
    message: string | null,
  ) => {
    const outcome = await change;
    focusNext.current = entry.id;
    if (outcome.kind !== "ok") fail(outcome.kind);
    else if (message !== null) notify(message);
    announceToReadChange();
  };

  const actions: ToReadRowActions = {
    onStart: (entry) => {
      if (entry.book === null) return;
      void startReading(
        {
          targetKind: "LibraryCatalogEntry",
          targetId: entry.book.catalogEntryId,
          copyId: entry.book.copyId,
        },
        "Reading",
      ).then((outcome) => {
        if (outcome.kind === "failed") notify(outcome.message);
        if (outcome.kind !== "created") return;
        notify(t("reading.start.started", { title: entry.title }), {
          label: t("reading.start.open"),
          to: `/reading/${outcome.readingId}`,
        });
        announceToReadChange();
        onReadingStarted();
      });
    },
    onEditNote: setDialog,
    onMove: (from, to) => {
      focusNext.current = entries?.[from]?.id ?? null;
      move(from, to);
    },
    onRemove: (entry, index) => {
      const neighbour = entries?.[index + 1] ?? entries?.[index - 1];
      focusNext.current = null;
      void remove(entry.id, entry.revision, entry.title).then((removed) => {
        if (!removed) return;
        focusNext.current = neighbour?.id ?? "none";
        setEntries(
          (current) => current?.filter((item) => item.id !== entry.id) ?? null,
        );
      });
    },
    onConnect: (entry, match) =>
      void settle(
        entry,
        connectToReadEntry(client, entry, match),
        t("toRead.match.connected", { title: match.title }),
      ),
    onDecline: (entry, match) =>
      void settle(entry, declineToReadMatch(client, entry, match), null),
  };

  const count = entries?.length ?? 0;
  const shown = entries?.slice(0, visible);
  return (
    <section
      ref={section}
      className="section first:mt-0"
      aria-labelledby="to-read-title"
    >
      <div className="section__head">
        <h2 id="to-read-title" className="t-h2">
          {t("toRead.title")}
        </h2>
        <button
          type="button"
          className="btn btn--secondary btn--sm"
          onClick={() => {
            setDialog("add");
          }}
        >
          {t("toRead.form.open")}
        </button>
      </div>
      {entries === null ? (
        failed ? (
          <div className="row">
            <p role="alert" className="status-text">
              {t("toRead.loadError")}
            </p>
            <button
              type="button"
              className="btn btn--secondary btn--sm"
              onClick={() => void load()}
            >
              {t("reading.retry")}
            </button>
          </div>
        ) : (
          <p role="status" className="status-text">
            {t("toRead.loading")}
          </p>
        )
      ) : (
        <>
          <p className="status-text mb-3">
            {count === 0 ? t("toRead.empty") : t("toRead.rule")}
          </p>
          {count === 0 ? null : (
            <ol
              ref={list}
              // Safari drops the list role of an unmarked list.
              role="list"
              className={
                drag.held === null
                  ? "item-list to-read"
                  : "item-list to-read to-read--dragging"
              }
              aria-labelledby="to-read-title"
            >
              {shown?.map((entry, index) => (
                <ToReadRow
                  key={entry.id}
                  client={client}
                  entry={entry}
                  index={index}
                  last={count - 1}
                  style={drag.styleOf(index)}
                  held={drag.held === index}
                  onHold={drag.start}
                  actions={actions}
                />
              ))}
            </ol>
          )}
          {count <= SHOWN_AT_FIRST ? null : (
            <button
              type="button"
              className="btn btn--secondary btn--sm mt-3"
              aria-expanded={visible > SHOWN_AT_FIRST}
              onClick={() => {
                setVisible(
                  visible < count ? showingMore(visible) : SHOWN_AT_FIRST,
                );
              }}
            >
              {visible >= count
                ? t("toRead.showFewer")
                : count <= SHOWN_MORE
                  ? t("toRead.showAll", { count })
                  : t("toRead.showMore", { shown: visible, count })}
            </button>
          )}
        </>
      )}
      <p role="status" className="sr-only">
        {announcement}
      </p>
      {dialog === "add" ? (
        <AddWantedBookDialog
          client={client}
          listed={entries ?? []}
          onClose={() => {
            setDialog(null);
          }}
          onAdded={(entry) => {
            setDialog(null);
            // It went to the end, which a very long list does not show.
            setVisible((shown) => Math.max(shown, SHOWN_MORE));
            notify(t("toRead.added", { title: entry.title }));
            announceToReadChange();
          }}
        />
      ) : dialog === null ? null : (
        <ToReadNoteDialog
          client={client}
          entry={dialog}
          onClose={() => {
            setDialog(null);
          }}
          onSaved={() => {
            setDialog(null);
            announceToReadChange();
          }}
        />
      )}
    </section>
  );
}
