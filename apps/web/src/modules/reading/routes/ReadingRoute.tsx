import { useCallback, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link, Navigate } from "react-router";

import { useServerLayer } from "../../../local/layer/serverLayerContext";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { Icon } from "../../../shared/ui/Icon";
import { PageHeader } from "../../../shared/ui/PageHeader";
import { useAuth, useHasServer } from "../../identity-access";
import { listReadings, type ReadingListItem } from "../api/readingApi";
import { ReadingGoals } from "../components/ReadingGoals";
import { ReadingRows } from "../components/ReadingRows";
import { ToReadSection } from "../components/ToReadSection";

type LoadState = "loading" | "ready" | "error";

export function ReadingRoute() {
  const { status, apiClient } = useAuth();
  if (status === "loading") return <ReadingPending />;
  if (status === "setup-required") return <Navigate to="/setup" replace />;
  if (status === "unauthenticated") return <Navigate to="/login" replace />;
  if (status === "error") return <ReadingError />;
  return <AuthenticatedReading client={apiClient} />;
}

function AuthenticatedReading({ client }: { client: LegivumApiClient }) {
  const { t } = useTranslation();
  const hasServer = useHasServer();
  const [items, setItems] = useState<readonly ReadingListItem[]>([]);
  const [nextCursor, setNextCursor] = useState<string | null>(null);
  const [state, setState] = useState<LoadState>("loading");
  const [loadingMore, setLoadingMore] = useState(false);
  const requestVersion = useRef(0);
  const { decisions } = useServerLayer();

  const load = useCallback(
    async (cursor?: string, quiet = false) => {
      const version = ++requestVersion.current;
      if (cursor === undefined && !quiet) setState("loading");
      if (cursor !== undefined) setLoadingMore(true);
      const outcome = await listReadings(client, cursor);
      if (version !== requestVersion.current) return;
      setLoadingMore(false);
      if (outcome.kind !== "ok") {
        setState("error");
        return;
      }
      setItems((current) =>
        cursor === undefined ? outcome.items : [...current, ...outcome.items],
      );
      setNextCursor(outcome.nextCursor);
      setState("ready");
    },
    [client],
  );

  useEffect(() => {
    queueMicrotask(() => void load(undefined, decisions > 0));
    return () => {
      requestVersion.current += 1;
    };
  }, [decisions, load]);

  const current = items.filter((item) => item.currentAttempt !== null);
  const history = items.filter((item) => item.currentAttempt === null);
  return (
    <section className="page page--medium">
      <PageHeader
        title={t("reading.title")}
        oneLine
        actions={
          hasServer ? (
            <Link to="/reading/notes" className="btn btn--secondary btn--sm">
              <Icon name="edit" size={16} />
              {t("notes.title")}
            </Link>
          ) : undefined
        }
      />

      {state === "loading" ? (
        <ReadingPending />
      ) : state === "error" ? (
        <ReadingError onRetry={() => void load()} />
      ) : items.length === 0 ? (
        <EmptyReading />
      ) : (
        <ReadingSection
          client={client}
          title={t("reading.current.title")}
          empty={t("reading.current.empty")}
          items={current}
        />
      )}
      <ToReadSection
        client={client}
        onReadingStarted={() => void load(undefined, true)}
      />
      {hasServer ? <ReadingGoals client={client} /> : null}
      {state !== "ready" || items.length === 0 ? null : (
        <ReadingSection
          client={client}
          title={t("reading.history.title")}
          empty={t("reading.history.empty")}
          items={history}
        />
      )}

      {state === "ready" && nextCursor !== null ? (
        <div className="mt-8 flex justify-center">
          <button
            type="button"
            disabled={loadingMore}
            onClick={() => void load(nextCursor)}
            className="btn btn--secondary"
          >
            {loadingMore ? t("reading.loadingMore") : t("reading.loadMore")}
          </button>
        </div>
      ) : null}
    </section>
  );
}

function ReadingSection({
  client,
  title,
  empty,
  items,
}: Readonly<{
  client: LegivumApiClient;
  title: string;
  empty: string;
  items: readonly ReadingListItem[];
}>) {
  return (
    <section className="section first:mt-0">
      <div className="section__head">
        <h2 className="t-h2">{title}</h2>
      </div>
      {items.length === 0 ? (
        <p className="status-text">{empty}</p>
      ) : (
        <ReadingRows client={client} items={items} />
      )}
    </section>
  );
}

function EmptyReading() {
  const { t } = useTranslation();
  return (
    <div className="empty">
      <h2>{t("reading.empty.title")}</h2>
      <p>{t("reading.empty.description")}</p>
      <Link to="/libraries" className="btn btn--primary mt-3">
        {t("reading.empty.openLibraries")}
      </Link>
    </div>
  );
}

function ReadingPending() {
  const { t } = useTranslation();
  return (
    <div role="status" className="pending-state">
      {t("reading.loading")}
    </div>
  );
}

function ReadingError({ onRetry }: { onRetry?: () => void }) {
  const { t } = useTranslation();
  return (
    <div role="alert" className="error-state">
      <h2>{t("reading.error.title")}</h2>
      <p>{t("reading.error.description")}</p>
      {onRetry === undefined ? null : (
        <button
          type="button"
          onClick={onRetry}
          className="btn btn--primary mt-3"
        >
          {t("reading.retry")}
        </button>
      )}
    </div>
  );
}
