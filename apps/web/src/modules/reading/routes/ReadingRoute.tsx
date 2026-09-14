import { useCallback, useEffect, useRef, useState } from "react";
import type { TFunction } from "i18next";
import { useTranslation } from "react-i18next";
import { Link, Navigate } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { PageHeader } from "../../../shared/ui/PageHeader";
import { useAuth } from "../../identity-access";
import {
  listReadings,
  type ReadingAttempt,
  type ReadingListItem,
} from "../api/readingApi";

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
  const { t, i18n } = useTranslation();
  const [items, setItems] = useState<readonly ReadingListItem[]>([]);
  const [nextCursor, setNextCursor] = useState<string | null>(null);
  const [state, setState] = useState<LoadState>("loading");
  const [loadingMore, setLoadingMore] = useState(false);
  const requestVersion = useRef(0);

  const load = useCallback(
    async (cursor?: string) => {
      const version = ++requestVersion.current;
      if (cursor === undefined) setState("loading");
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
    queueMicrotask(() => void load());
    return () => {
      requestVersion.current += 1;
    };
  }, [load]);

  const current = items.filter((item) => item.currentAttempt !== null);
  const history = items.filter((item) => item.currentAttempt === null);
  return (
    <section className="page-shell">
      <PageHeader
        context={t("reading.eyebrow")}
        title={t("reading.title")}
        description={t("reading.description")}
        actions={
          <Link to="/" className="button-secondary">
            {t("reading.backHome")}
          </Link>
        }
      />

      {state === "loading" ? (
        <div className="mt-8">
          <ReadingPending />
        </div>
      ) : state === "error" ? (
        <div className="mt-8">
          <ReadingError onRetry={() => void load()} />
        </div>
      ) : items.length === 0 ? (
        <EmptyReading />
      ) : (
        <div className="mt-8 grid gap-10 lg:grid-cols-[minmax(0,1.35fr)_minmax(18rem,0.65fr)] lg:items-start">
          <ReadingSection
            title={t("reading.current.title")}
            empty={t("reading.current.empty")}
          >
            {current.map((item) => (
              <ReadingCard key={item.id} item={item} locale={i18n.language} />
            ))}
          </ReadingSection>
          <ReadingSection
            title={t("reading.history.title")}
            empty={t("reading.history.empty")}
            compact
          >
            {history.map((item) => (
              <ReadingCard
                key={item.id}
                item={item}
                locale={i18n.language}
                compact
              />
            ))}
          </ReadingSection>
        </div>
      )}

      {state === "ready" && nextCursor !== null ? (
        <button
          type="button"
          disabled={loadingMore}
          onClick={() => void load(nextCursor)}
          className="mt-8 inline-flex min-h-11 items-center rounded-full border border-line bg-paper px-6 text-sm font-semibold text-ink shadow-sm disabled:opacity-70"
        >
          {loadingMore ? t("reading.loadingMore") : t("reading.loadMore")}
        </button>
      ) : null}
    </section>
  );
}

function ReadingSection({
  title,
  empty,
  compact = false,
  children,
}: Readonly<{
  title: string;
  empty: string;
  compact?: boolean;
  children: React.ReactNode;
}>) {
  const count = Array.isArray(children) ? children.length : 1;
  return (
    <section>
      <h2 className="font-display text-2xl font-semibold text-ink">{title}</h2>
      {count === 0 ? (
        <p className="mt-4 rounded-2xl border border-dashed border-line bg-paper/50 p-6 text-sm leading-6 text-muted">
          {empty}
        </p>
      ) : (
        <div className={`mt-4 grid gap-4 ${compact ? "" : "sm:grid-cols-2"}`}>
          {children}
        </div>
      )}
    </section>
  );
}

function ReadingCard({
  item,
  locale,
  compact = false,
}: Readonly<{
  item: ReadingListItem;
  locale: string;
  compact?: boolean;
}>) {
  const { t } = useTranslation();
  return (
    <article className="reading-record">
      <div className={compact ? "" : "min-h-24"}>
        <p className="text-xs font-bold uppercase tracking-eyebrow text-brand">
          {item.currentAttempt === null
            ? t("reading.history.completed")
            : t(`reading.status.${item.currentAttempt.status}`)}
        </p>
        <h3 className="mt-2 font-display text-xl font-semibold leading-tight text-ink">
          {item.title}
        </h3>
        <p className="mt-2 text-xs text-muted">
          {formatDate(item.activityAt, locale)}
        </p>
        {item.currentAttempt?.latestProgress === null ||
        item.currentAttempt === null ? null : (
          <p className="mt-3 text-sm font-semibold text-ink">
            {formatProgress(item.currentAttempt, t)}
          </p>
        )}
      </div>
      <Link
        to={`/reading/${item.id}`}
        className="mt-4 inline-flex min-h-10 items-center text-xs font-bold text-brand underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand"
      >
        {t("reading.openHistory")}
      </Link>
    </article>
  );
}

function formatProgress(attempt: ReadingAttempt, t: TFunction): string {
  const progress = attempt.latestProgress;
  if (progress === null) return "";
  return t(`reading.units.value.${progress.unit}`, { value: progress.value });
}

function formatDate(value: string, locale: string): string {
  return new Intl.DateTimeFormat(locale, { dateStyle: "medium" }).format(
    new Date(value),
  );
}

function EmptyReading() {
  const { t } = useTranslation();
  return (
    <div className="empty-state mt-8">
      <h2>{t("reading.empty.title")}</h2>
      <p>{t("reading.empty.description")}</p>
      <Link to="/libraries" className="button-primary mt-6">
        {t("reading.empty.openLibraries")}
      </Link>
    </div>
  );
}

function ReadingPending() {
  const { t } = useTranslation();
  return (
    <div role="status" className="pending-state text-muted">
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
        <button type="button" onClick={onRetry} className="button-primary mt-6">
          {t("reading.retry")}
        </button>
      )}
    </div>
  );
}
