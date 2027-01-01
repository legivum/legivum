import {
  useCallback,
  useEffect,
  useRef,
  useState,
  type SyntheticEvent,
} from "react";
import { useTranslation } from "react-i18next";
import { Link, Navigate, useSearchParams } from "react-router";

import { useServerLayer } from "../../../local/layer/serverLayerContext";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { PageHeader } from "../../../shared/ui/PageHeader";
import { useAuth } from "../../identity-access";
import {
  listReadingNotes,
  type ReadingNoteListItem,
} from "../api/readingNoteApi";
import { ShareQuote } from "../quote/ShareQuote";
import { ReadingNoteCard } from "../components/ReadingNoteCard";
import {
  ReadingNoteDialog,
  RemoveNoteDialog,
} from "../components/ReadingNoteDialogs";

export function ReadingNotesRoute() {
  const { status, apiClient } = useAuth();
  if (status === "loading") return <NotesPending />;
  if (status === "setup-required") return <Navigate to="/setup" replace />;
  if (status === "unauthenticated") return <Navigate to="/login" replace />;
  if (status === "error") return <Navigate to="/" replace />;
  return <AllNotes client={apiClient} />;
}

function AllNotes({ client }: Readonly<{ client: LegivumApiClient }>) {
  const { t } = useTranslation();
  const { decisions } = useServerLayer();
  const [params, setParams] = useSearchParams();
  const query = params.get("q")?.trim() ?? "";
  const [state, setState] = useState<"loading" | "ready" | "error">("loading");
  const [items, setItems] = useState<readonly ReadingNoteListItem[]>([]);
  const [nextCursor, setNextCursor] = useState<string | null>(null);
  const [loadingMore, setLoadingMore] = useState(false);
  const [open, setOpen] = useState<Readonly<{
    kind: "share" | "edit" | "remove";
    item: ReadingNoteListItem;
  }> | null>(null);
  const requestVersion = useRef(0);

  const load = useCallback(
    async (cursor?: string) => {
      const version = ++requestVersion.current;
      if (cursor === undefined) setState("loading");
      else setLoadingMore(true);
      const page = await listReadingNotes(client, query, cursor);
      if (version !== requestVersion.current) return;
      setLoadingMore(false);
      if (page === null) {
        setState("error");
        return;
      }
      setItems((current) =>
        cursor === undefined ? page.items : [...current, ...page.items],
      );
      setNextCursor(page.nextCursor);
      setState("ready");
    },
    [client, query],
  );

  useEffect(() => {
    queueMicrotask(() => void load());
    return () => {
      requestVersion.current += 1;
    };
  }, [decisions, load]);

  const search = (event: SyntheticEvent<HTMLFormElement>) => {
    event.preventDefault();
    const value = new FormData(event.currentTarget).get("q");
    const words = typeof value === "string" ? value.trim() : "";
    setParams(words === "" ? {} : { q: words });
  };
  const done = () => {
    setOpen(null);
    void load();
  };

  return (
    <section className="page page--medium">
      <PageHeader
        crumbs={[{ label: t("reading.title"), to: "/reading" }]}
        title={t("notes.title")}
        meta={t("notes.private")}
      />
      <form role="search" className="mb-4 flex gap-2" onSubmit={search}>
        <input
          key={query}
          name="q"
          type="search"
          className="input min-w-0 flex-1"
          defaultValue={query}
          maxLength={100}
          placeholder={t("notes.searchHint")}
          aria-label={t("notes.search")}
        />
        <button type="submit" className="btn btn--primary">
          {t("search.submit")}
        </button>
      </form>
      {state === "loading" ? (
        <NotesPending />
      ) : state === "error" ? (
        <div role="alert" className="error-state">
          <p>{t("notes.loadFailed")}</p>
          <button
            type="button"
            className="btn btn--primary mt-3"
            onClick={() => void load()}
          >
            {t("notes.retry")}
          </button>
        </div>
      ) : items.length === 0 ? (
        <div className="empty">
          <h2>{t(query === "" ? "notes.emptyTitle" : "notes.noneFound")}</h2>
          <p>{t(query === "" ? "notes.emptyHint" : "notes.noneFoundHint")}</p>
        </div>
      ) : (
        <ul className="item-list">
          {items.map((item) => {
            const { note, title, book } = item;
            return (
              <li key={note.id}>
                <ReadingNoteCard
                  note={note}
                  heading={
                    <h2 className="t-h3 serif">
                      {book === null ? (
                        title
                      ) : (
                        <Link
                          className="link"
                          to={`/libraries/${book.libraryId}/copies/${book.copyId}`}
                        >
                          {title}
                        </Link>
                      )}
                    </h2>
                  }
                  onShare={() => {
                    setOpen({ kind: "share", item });
                  }}
                  onEdit={() => {
                    setOpen({ kind: "edit", item });
                  }}
                  onRemove={() => {
                    setOpen({ kind: "remove", item });
                  }}
                />
              </li>
            );
          })}
        </ul>
      )}
      {state === "ready" && nextCursor !== null ? (
        <button
          type="button"
          className="btn btn--secondary mx-auto mt-8 flex"
          disabled={loadingMore}
          onClick={() => void load(nextCursor)}
        >
          {t(loadingMore ? "notes.loading" : "notes.more")}
        </button>
      ) : null}
      {open === null ? null : open.kind === "edit" ? (
        <ReadingNoteDialog
          client={client}
          workId={open.item.note.workId}
          note={open.item.note}
          onClose={() => {
            setOpen(null);
          }}
          onSaved={done}
        />
      ) : open.kind === "share" ? (
        <ShareQuote
          client={client}
          note={open.item.note}
          title={open.item.title}
          book={open.item.book}
          onClose={() => {
            setOpen(null);
          }}
        />
      ) : (
        <RemoveNoteDialog
          client={client}
          note={open.item.note}
          onClose={() => {
            setOpen(null);
          }}
          onRemoved={done}
        />
      )}
    </section>
  );
}

function NotesPending() {
  const { t } = useTranslation();
  return (
    <div role="status" className="pending-state">
      {t("notes.loading")}
    </div>
  );
}
