import { useCallback, useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link, Navigate, useParams } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { useAuth } from "../../identity-access";
import { getReading, type ReadingDetail } from "../api/readingApi";
import { ReadingAttemptControls } from "../components/ReadingAttemptControls";
import { ReadingSessionTimer } from "../components/ReadingSessionTimer";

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
  }, [load]);

  if (state === "loading") return <DetailPending />;
  if (state !== "ready" || reading === null) {
    return (
      <section className="mx-auto min-h-[calc(100dvh-5rem)] w-full max-w-3xl px-5 py-12 sm:px-8">
        <Link
          to="/reading"
          className="text-sm font-semibold text-brand underline-offset-4 hover:underline"
        >
          {t("reading.detail.back")}
        </Link>
        <div
          role="alert"
          className="mt-6 rounded-2xl border border-line bg-paper p-8"
        >
          <h1 className="font-display text-2xl font-semibold">
            {state === "unavailable"
              ? t("reading.detail.unavailable")
              : t("reading.error.title")}
          </h1>
        </div>
      </section>
    );
  }

  const currentAttempt =
    reading.attempts.find(
      (attempt) => attempt.status === "Reading" || attempt.status === "Paused",
    ) ?? null;

  return (
    <section className="mx-auto min-h-[calc(100dvh-5rem)] w-full max-w-4xl px-5 py-8 sm:px-8 sm:py-12">
      <Link
        to="/reading"
        className="inline-flex min-h-11 items-center text-sm font-semibold text-brand underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-brand"
      >
        {t("reading.detail.back")}
      </Link>
      <header className="mt-4 border-b border-line pb-7">
        <p className="text-sm font-semibold uppercase tracking-eyebrow text-brand">
          {t("reading.detail.eyebrow")}
        </p>
        <h1 className="mt-2 font-display text-4xl font-semibold tracking-tight text-ink sm:text-5xl">
          {reading.title}
        </h1>
      </header>
      <ReadingSessionTimer
        client={client}
        readingId={reading.id}
        currentAttempt={currentAttempt}
        onProgressChanged={load}
      />
      <ol className="mt-8 grid gap-5">
        {reading.attempts.map((attempt, index) => (
          <li key={attempt.id}>
            <article className="rounded-2xl border border-line bg-paper/80 p-5 shadow-sm sm:p-6">
              <div className="flex flex-wrap items-start justify-between gap-3">
                <div>
                  <p className="text-xs font-bold uppercase tracking-eyebrow text-brand">
                    {t("reading.detail.attempt", {
                      number: reading.attempts.length - index,
                    })}
                  </p>
                  <h2 className="mt-2 font-display text-2xl font-semibold">
                    {t(`reading.status.${attempt.status}`)}
                  </h2>
                </div>
                <p className="text-sm text-muted">
                  {formatDate(attempt.createdAt, i18n.language)}
                </p>
              </div>
              {attempt.latestProgress === null ? (
                <p className="mt-4 text-sm text-muted">
                  {t("reading.detail.noProgress")}
                </p>
              ) : (
                <p className="mt-4 text-lg font-semibold text-ink">
                  {t(`reading.units.value.${attempt.latestProgress.unit}`, {
                    value: attempt.latestProgress.value,
                  })}
                </p>
              )}
              {attempt.progress.length === 0 ? null : (
                <details className="mt-4 rounded-xl border border-line bg-canvas/60 p-4">
                  <summary className="min-h-10 cursor-pointer content-center text-sm font-semibold text-brand">
                    {t("reading.detail.progressHistory")}
                  </summary>
                  <ol className="mt-3 grid gap-2">
                    {attempt.progress.map((progress) => (
                      <li
                        key={progress.id}
                        className="flex flex-wrap justify-between gap-2 border-t border-line pt-2 text-sm"
                      >
                        <span className="font-semibold">
                          {t(`reading.units.value.${progress.unit}`, {
                            value: progress.value,
                          })}
                        </span>
                        <time
                          className="text-muted"
                          dateTime={progress.occurredAt}
                        >
                          {formatDate(progress.occurredAt, i18n.language)}
                        </time>
                      </li>
                    ))}
                  </ol>
                </details>
              )}
              <ReadingAttemptControls
                client={client}
                attempt={attempt}
                onChanged={load}
              />
            </article>
          </li>
        ))}
      </ol>
      {reading.isHistoryTruncated ? (
        <p className="mt-5 text-sm text-muted">
          {t("reading.detail.truncated")}
        </p>
      ) : null}
    </section>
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
    <div
      role="status"
      className="mx-auto mt-12 grid min-h-52 max-w-3xl place-items-center rounded-2xl border border-line bg-paper/60 p-8 text-muted"
    >
      {t("reading.loading")}
    </div>
  );
}
