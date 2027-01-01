import {
  useCallback,
  useEffect,
  useRef,
  useState,
  type KeyboardEvent,
} from "react";
import { useTranslation } from "react-i18next";
import { Link, Navigate, useParams, useSearchParams } from "react-router";

import { LoadFailure } from "../../../offline";
import { useServerLayer } from "../../../local/layer/serverLayerContext";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { BookCover } from "../../../shared/ui/BookCover";
import { Icon } from "../../../shared/ui/Icon";
import { Breadcrumbs, PageHeader } from "../../../shared/ui/PageHeader";
import { useAuth } from "../../identity-access";
import { PrivateBookCover } from "../../media";
import { getReading, type ReadingDetail } from "../api/readingApi";
import { BookNotes } from "../components/BookNotes";
import { ReadingDaysPanel } from "../components/ReadingDaysPanel";
import { ReadingHistoryPanel } from "../components/ReadingHistoryPanel";
import { ReadingLifecycleControls } from "../components/ReadingLifecycleControls";
import { ReadingProgressForm } from "../components/ReadingProgressForm";
import { ReadingSessionTimer } from "../components/ReadingSessionTimer";
import { WorkRating } from "../components/WorkRating";

export function ReadingDetailRoute() {
  const { status, apiClient } = useAuth();
  const { readingId } = useParams();
  if (status === "loading") return <DetailPending />;
  if (status === "setup-required") return <Navigate to="/setup" replace />;
  if (status === "unauthenticated") return <Navigate to="/login" replace />;
  if (status === "error" || readingId === undefined)
    return <Navigate to="/reading" replace />;
  return (
    <AuthenticatedReadingDetail client={apiClient} readingId={readingId} />
  );
}

function AuthenticatedReadingDetail({
  client,
  readingId,
}: Readonly<{ client: LegivumApiClient; readingId: string }>) {
  const { t, i18n } = useTranslation();
  const [reading, setReading] = useState<ReadingDetail | null>(null);
  const [state, setState] = useState<
    "loading" | "ready" | "unavailable" | "error"
  >("loading");
  const [search] = useSearchParams();
  const [activeTab, setActiveTab] = useState<"reading" | "history">(
    search.get("tab") === "history" ? "history" : "reading",
  );
  // Counts what the timer did to sessions, so that the reading days follow.
  const [sessionChanges, setSessionChanges] = useState(0);
  const { decisions } = useServerLayer();
  const ratingRef = useRef<HTMLDivElement>(null);
  const tabRefs = useRef<(HTMLButtonElement | null)[]>([]);
  const tabs = ["reading", "history"] as const;

  const moveTabFocus = (
    event: KeyboardEvent<HTMLButtonElement>,
    currentIndex: number,
  ) => {
    let nextIndex: number | null = null;
    if (event.key === "ArrowRight")
      nextIndex = (currentIndex + 1) % tabs.length;
    if (event.key === "ArrowLeft")
      nextIndex = (currentIndex - 1 + tabs.length) % tabs.length;
    if (event.key === "Home") nextIndex = 0;
    if (event.key === "End") nextIndex = tabs.length - 1;
    if (nextIndex === null) return;
    const nextTab = tabs[nextIndex];
    if (nextTab === undefined) return;

    event.preventDefault();
    setActiveTab(nextTab);
    tabRefs.current[nextIndex]?.focus();
  };

  const load = useCallback(async () => {
    const outcome = await getReading(client, readingId);
    if (outcome.kind === "ok") {
      setReading(outcome.reading);
      setState("ready");
      return;
    }
    setState(outcome.kind === "not-found" ? "unavailable" : "error");
  }, [client, readingId]);

  useEffect(() => {
    queueMicrotask(() => void load());
  }, [decisions, load]);

  if (state === "loading") return <DetailPending />;
  if (state !== "ready" || reading === null) {
    return (
      <section className="page page--narrow">
        <PageHeader
          crumbs={[{ label: t("reading.title"), to: "/reading" }]}
          title={
            state === "unavailable"
              ? t("reading.detail.unavailable")
              : t("reading.title")
          }
        />
        {state === "unavailable" ? null : (
          <LoadFailure
            title={t("reading.error.title")}
            onRetry={() => void load()}
          />
        )}
      </section>
    );
  }

  const currentAttempt =
    reading.attempts.find(
      (attempt) =>
        attempt.trashedAt === null &&
        (attempt.status === "Reading" || attempt.status === "Paused"),
    ) ?? null;

  const status = currentAttempt?.status ?? null;
  return (
    <section className="page page--narrow">
      <div className="page-head">
        <Breadcrumbs crumbs={[{ label: t("reading.title"), to: "/reading" }]} />
        <div className="flex items-center gap-4">
          <span className="w-14 flex-none">
            <BookCover
              seed={reading.title}
              design={reading.book?.coverDesign}
              title={reading.title}
              mark={status === null ? null : "reading"}
            >
              {reading.book == null ? null : (
                <PrivateBookCover
                  client={client}
                  libraryId={reading.book.libraryId}
                  catalogEntryId={reading.book.catalogEntryId}
                  refreshVersion={0}
                  offline={false}
                />
              )}
            </BookCover>
          </span>
          <div className="min-w-0">
            <h1 className="t-title serif">{reading.title}</h1>
            <div className="mt-1 flex flex-wrap items-center gap-2">
              {status === null ? null : (
                <span className="marker marker--brand">
                  {t(`reading.status.${status}`)}
                </span>
              )}
              {reading.book == null ? null : (
                <Link
                  to={`/libraries/${reading.book.libraryId}/copies/${reading.book.copyId}`}
                  state={{ readingId: reading.id }}
                  className="btn btn--ghost btn--sm"
                >
                  <Icon name="book" />
                  {t("reading.detail.openBook")}
                </Link>
              )}
            </div>
          </div>
        </div>
      </div>
      <div className="mb-5">
        <WorkRating
          sliderRef={ratingRef}
          client={client}
          workId={reading.workId}
          rating={reading.rating ?? null}
          finished={
            currentAttempt === null &&
            reading.attempts.some(
              (attempt) =>
                attempt.trashedAt === null && attempt.status === "Completed",
            )
          }
        />
      </div>
      <div
        role="tablist"
        aria-label={t("reading.detail.sections")}
        className="segmented mb-5"
      >
        {tabs.map((tab, index) => (
          <button
            key={tab}
            ref={(element) => {
              tabRefs.current[index] = element;
            }}
            id={`reading-detail-tab-${tab}`}
            type="button"
            role="tab"
            aria-selected={activeTab === tab}
            aria-controls={`reading-detail-panel-${tab}`}
            tabIndex={activeTab === tab ? 0 : -1}
            onClick={() => {
              setActiveTab(tab);
            }}
            onKeyDown={(event) => {
              moveTabFocus(event, index);
            }}
          >
            {t(`reading.detail.tabs.${tab}`)}
          </button>
        ))}
      </div>
      <div
        id="reading-detail-panel-reading"
        role="tabpanel"
        aria-labelledby="reading-detail-tab-reading"
        hidden={activeTab !== "reading"}
        className="stack"
      >
        {currentAttempt === null ? (
          <div className="empty">
            <h2>{t("reading.current.emptyTitle")}</h2>
            <p>{t("reading.current.emptyDescription")}</p>
          </div>
        ) : (
          <article className="panel" aria-labelledby="progress-title">
            <div className="flex flex-wrap items-baseline justify-between gap-2">
              <h2 id="progress-title" className="t-h3">
                {t("reading.progress.current")}
              </h2>
              {currentAttempt.latestProgress === null ? (
                <p className="status-text">{t("reading.detail.noProgress")}</p>
              ) : (
                <p className="m-0 text-xl font-semibold">
                  {t(
                    `reading.units.value.${currentAttempt.latestProgress.unit}`,
                    { value: currentAttempt.latestProgress.value },
                  )}
                </p>
              )}
            </div>
            <div className="mt-4">
              <ReadingProgressForm
                client={client}
                attempt={currentAttempt}
                valueLabel={t("reading.progress.value")}
                submitLabel={t("reading.progress.save")}
                onChanged={load}
              />
            </div>
            <ProgressHistory attempt={currentAttempt} locale={i18n.language} />
          </article>
        )}
        <ReadingSessionTimer
          client={client}
          readingId={reading.id}
          currentAttempt={currentAttempt}
          onSessionsChanged={() => {
            setSessionChanges((count) => count + 1);
          }}
          onProgressSaved={load}
        />
        {currentAttempt === null ? null : (
          <ReadingLifecycleControls
            client={client}
            attempt={currentAttempt}
            onChanged={load}
            // These controls are gone now; the rating is what comes next.
            onCompleted={() => ratingRef.current?.focus()}
          />
        )}
      </div>
      <div
        id="reading-detail-panel-history"
        role="tabpanel"
        aria-labelledby="reading-detail-tab-history"
        hidden={activeTab !== "history"}
        className="grid gap-8"
      >
        <ReadingDaysPanel
          key={reading.id}
          client={client}
          readingId={reading.id}
          locale={i18n.language}
          refreshKey={sessionChanges}
        />
        <ReadingHistoryPanel
          client={client}
          attempts={reading.attempts}
          locale={i18n.language}
          onChanged={load}
        />
      </div>
      <BookNotes
        key={reading.workId}
        client={client}
        workId={reading.workId}
        title={reading.title}
        book={reading.book ?? null}
        currentPage={
          currentAttempt?.latestProgress?.unit === "Page"
            ? Number(currentAttempt.latestProgress.value)
            : null
        }
      />
      {reading.isHistoryTruncated ? (
        <p className="status-text mt-5">{t("reading.detail.truncated")}</p>
      ) : null}
    </section>
  );
}

function ProgressHistory({
  attempt,
  locale,
}: Readonly<{
  attempt: ReadingDetail["attempts"][number];
  locale: string;
}>) {
  const { t } = useTranslation();
  if (attempt.progress.length === 0) return null;
  return (
    <details className="disclosure mt-3">
      <summary>{t("reading.detail.progressHistory")}</summary>
      <ol className="mt-1 grid gap-2 p-0">
        {attempt.progress.map((progress) => (
          <li
            key={progress.id}
            className="flex flex-wrap justify-between gap-2 border-t border-line pt-2 text-sm list-none"
          >
            <span className="font-semibold">
              {t(`reading.units.value.${progress.unit}`, {
                value: progress.value,
              })}
            </span>
            <time className="text-muted" dateTime={progress.occurredAt}>
              {formatDate(progress.occurredAt, locale)}
            </time>
          </li>
        ))}
      </ol>
    </details>
  );
}

function formatDate(value: string, locale: string): string {
  return new Intl.DateTimeFormat(locale, { dateStyle: "medium" }).format(
    new Date(value),
  );
}

function DetailPending() {
  const { t } = useTranslation();
  return (
    <div role="status" className="pending-state">
      {t("reading.loading")}
    </div>
  );
}
