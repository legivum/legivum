import { useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import type { ReadingProgressOutboxOperation } from "../../../offline/localDataStore";
import type { ProgressUnit, ReadingAttempt } from "../api/readingApi";
import { useReadingProgressSync } from "../sync/readingProgressSyncContext";

const inputClass =
  "min-h-11 rounded-xl border border-line bg-canvas px-3 text-ink shadow-inner focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand";

export function ReadingProgressForm({
  attempt,
  readingId,
  initialValue,
  occurredAt = null,
  valueLabel,
  submitLabel,
  onChanged,
  onSaved,
  onPendingChange,
}: Readonly<{
  attempt: ReadingAttempt;
  readingId: string;
  initialValue?: number | string | undefined;
  occurredAt?: string | null;
  valueLabel: string;
  submitLabel: string;
  onChanged: () => Promise<void>;
  onSaved?: () => void;
  onPendingChange?: (pending: boolean) => void;
}>) {
  const { t } = useTranslation();
  const sync = useReadingProgressSync();
  const operation = sync.operations.find(
    (candidate) => candidate.readingAttemptId === attempt.id,
  );
  const appliedVersion = sync.appliedVersions[attempt.id] ?? 0;
  const observedAppliedVersion = useRef(appliedVersion);
  const refreshedTerminal = useRef<string | null>(null);
  const [unit, setUnit] = useState<ProgressUnit>(
    attempt.latestProgress?.unit ?? "Page",
  );
  const [value, setValue] = useState(
    initialValue === undefined ? "" : String(initialValue),
  );
  const [pending, setPending] = useState(false);
  const [message, setMessage] = useState<string | null>(null);

  useEffect(() => {
    if (appliedVersion === observedAppliedVersion.current) return;
    observedAppliedVersion.current = appliedVersion;
    void onChanged();
  }, [appliedVersion, onChanged]);

  useEffect(() => {
    if (operation === undefined || !isTerminal(operation)) return;
    const terminalKey = `${operation.operationId}:${operation.state}`;
    if (refreshedTerminal.current === terminalKey) return;
    refreshedTerminal.current = terminalKey;
    void onChanged();
  }, [onChanged, operation]);

  const save = async () => {
    const numericValue = Number(value);
    if (!progressValueIsValid(unit, numericValue)) {
      setMessage(t("reading.progress.invalid"));
      return;
    }

    setPending(true);
    onPendingChange?.(true);
    setMessage(null);
    const outcome = await sync.enqueue({
      expectedRevision: attempt.revision,
      observedAt: occurredAt,
      readingAttemptId: attempt.id,
      readingId,
      unit,
      value: numericValue,
    });
    if (outcome.kind === "enqueued") {
      setValue("");
      setMessage(t("reading.progress.sync.queued"));
      onSaved?.();
    } else if (outcome.kind === "already-unresolved") {
      setMessage(t("reading.progress.sync.alreadyPending"));
    } else if (outcome.kind === "full") {
      setMessage(t("reading.progress.sync.full"));
    } else {
      setMessage(t("reading.progress.sync.unavailable"));
    }
    setPending(false);
    onPendingChange?.(false);
  };

  return (
    <form
      onSubmit={(event) => {
        event.preventDefault();
        void save();
      }}
    >
      <fieldset
        disabled={pending || operation !== undefined || !sync.available}
        className="contents"
      >
        <div className="grid grid-cols-[minmax(0,1fr)_minmax(7rem,auto)] gap-2">
          <label className="text-xs font-semibold text-muted">
            {valueLabel}
            <input
              value={value}
              onChange={(event) => {
                setValue(event.target.value);
              }}
              type="number"
              min="0"
              step={unit === "Percent" ? "0.01" : "1"}
              required
              className={`mt-2 w-full ${inputClass}`}
            />
          </label>
          <label className="text-xs font-semibold text-muted">
            {t("reading.progress.unit")}
            <select
              value={unit}
              onChange={(event) => {
                setUnit(event.target.value as ProgressUnit);
              }}
              className={`mt-2 w-full ${inputClass}`}
            >
              <option value="Page">{t("reading.units.page")}</option>
              <option value="Percent">{t("reading.units.percent")}</option>
              <option value="Location">{t("reading.units.location")}</option>
              <option value="Seconds">{t("reading.units.seconds")}</option>
            </select>
          </label>
        </div>
        <button
          type="submit"
          className="mt-3 inline-flex min-h-10 items-center rounded-full bg-brand px-5 text-xs font-bold text-brand-contrast focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand disabled:opacity-70"
        >
          {pending ? t("reading.saving") : submitLabel}
        </button>
      </fieldset>
      {operation === undefined ? null : (
        <OutboxStatus
          operation={operation}
          draining={sync.draining}
          pending={pending}
          onRecover={async () => {
            setPending(true);
            const changed = await sync.recover(operation.operationId);
            setMessage(
              changed
                ? t("reading.progress.sync.requeued")
                : t("reading.progress.sync.actionError"),
            );
            setPending(false);
          }}
          onRemove={async () => {
            setPending(true);
            const changed = await sync.remove(operation.operationId);
            if (changed) {
              setUnit(operation.unit);
              setValue(String(operation.value));
            }
            setMessage(
              changed
                ? t("reading.progress.sync.removed")
                : t("reading.progress.sync.actionError"),
            );
            setPending(false);
          }}
          onRetry={async () => {
            setPending(true);
            const changed = await sync.retry(operation.operationId);
            setMessage(
              changed
                ? t("reading.progress.sync.requeued")
                : t("reading.progress.sync.actionError"),
            );
            setPending(false);
          }}
        />
      )}
      {sync.available ? null : (
        <p role="status" className="mt-3 text-xs leading-5 text-muted">
          {t("reading.progress.sync.unavailable")}
        </p>
      )}
      {message === null ? null : (
        <p role="status" className="mt-3 text-xs leading-5 text-muted">
          {message}
        </p>
      )}
    </form>
  );
}

function OutboxStatus({
  operation,
  draining,
  pending,
  onRecover,
  onRemove,
  onRetry,
}: Readonly<{
  operation: ReadingProgressOutboxOperation;
  draining: boolean;
  pending: boolean;
  onRecover: () => Promise<void>;
  onRemove: () => Promise<void>;
  onRetry: () => Promise<void>;
}>) {
  const { t } = useTranslation();
  const terminal = isTerminal(operation);
  const canRetry =
    operation.state === "Retryable" ||
    (operation.state === "InterventionRequired" &&
      operation.failureCode === "retry_exhausted");
  const canRecover = operation.state === "Conflict";
  const descriptionKey =
    operation.state === "Pending"
      ? draining
        ? "syncing"
        : "pending"
      : operation.state === "Retryable"
        ? "retryable"
        : operation.state === "Conflict"
          ? "conflict"
          : operation.state === "Rejected"
            ? "rejected"
            : "intervention";
  return (
    <div
      role={terminal ? "alert" : "status"}
      className="mt-4 rounded-xl border border-accent bg-accent-soft/35 p-4 text-xs leading-5 text-ink"
    >
      <p className="font-bold">
        {t(`reading.progress.sync.${descriptionKey}`)}
      </p>
      <p className="mt-1 text-muted">
        {t(`reading.units.value.${operation.unit}`, {
          value: operation.value,
        })}
      </p>
      {canRetry || terminal ? (
        <div className="mt-3 flex flex-wrap gap-2">
          {canRetry ? (
            <button
              type="button"
              disabled={pending}
              onClick={() => void onRetry()}
              className="min-h-10 rounded-full bg-brand px-4 font-bold text-brand-contrast disabled:opacity-70"
            >
              {t("reading.progress.sync.retry")}
            </button>
          ) : canRecover ? (
            <button
              type="button"
              disabled={pending}
              onClick={() => void onRecover()}
              className="min-h-10 rounded-full bg-brand px-4 font-bold text-brand-contrast disabled:opacity-70"
            >
              {t("reading.progress.sync.recover")}
            </button>
          ) : null}
          {terminal ? (
            <button
              type="button"
              disabled={pending}
              onClick={() => void onRemove()}
              className="min-h-10 rounded-full border border-line bg-paper px-4 font-bold text-ink disabled:opacity-70"
            >
              {t("reading.progress.sync.remove")}
            </button>
          ) : null}
        </div>
      ) : null}
    </div>
  );
}

function isTerminal(operation: ReadingProgressOutboxOperation): boolean {
  return (
    operation.state === "Conflict" ||
    operation.state === "Rejected" ||
    operation.state === "InterventionRequired"
  );
}

function progressValueIsValid(unit: ProgressUnit, value: number): boolean {
  if (!Number.isFinite(value) || value < 0) return false;
  if (unit === "Percent") {
    return value <= 100 && Number.isInteger(value * 1_000);
  }
  return Number.isInteger(value) && value <= 100_000_000;
}
