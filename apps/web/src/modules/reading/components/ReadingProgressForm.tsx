import { useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import type { ReadingProgressOutboxOperation } from "../../../offline/localDataStore";
import type { ProgressUnit, ReadingAttempt } from "../api/readingApi";
import { useReadingProgressSync } from "../sync/readingProgressSyncContext";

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
        <div className="row items-end">
          <label className="field">
            <span className="field__label">{valueLabel}</span>
            <input
              value={value}
              onChange={(event) => {
                setValue(event.target.value);
              }}
              type="number"
              min="0"
              step={unit === "Percent" ? "0.01" : "1"}
              required
              className="input w-32"
            />
          </label>
          <label className="field">
            <span className="field__label">{t("reading.progress.unit")}</span>
            <select
              value={unit}
              onChange={(event) => {
                setUnit(event.target.value as ProgressUnit);
              }}
              className="input w-auto"
            >
              <option value="Page">{t("reading.units.page")}</option>
              <option value="Percent">{t("reading.units.percent")}</option>
              <option value="Location">{t("reading.units.location")}</option>
              <option value="Seconds">{t("reading.units.seconds")}</option>
            </select>
          </label>
          <button type="submit" className="btn btn--primary">
            {pending ? t("reading.saving") : submitLabel}
          </button>
        </div>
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
        <p role="status" className="status-text mt-3">
          {t("reading.progress.sync.unavailable")}
        </p>
      )}
      {message === null ? null : (
        <p role="status" className="status-text mt-3">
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
      className="notice notice--warn mt-4"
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
              className="btn btn--primary"
            >
              {t("reading.progress.sync.retry")}
            </button>
          ) : canRecover ? (
            <button
              type="button"
              disabled={pending}
              onClick={() => void onRecover()}
              className="btn btn--primary"
            >
              {t("reading.progress.sync.recover")}
            </button>
          ) : null}
          {terminal ? (
            <button
              type="button"
              disabled={pending}
              onClick={() => void onRemove()}
              className="btn btn--secondary"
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
