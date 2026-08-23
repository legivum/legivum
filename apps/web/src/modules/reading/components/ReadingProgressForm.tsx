import { useState } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import {
  appendReadingProgress,
  type ProgressUnit,
  type ReadingAttempt,
} from "../api/readingApi";

const inputClass =
  "min-h-11 rounded-xl border border-line bg-canvas px-3 text-ink shadow-inner focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand";

export function ReadingProgressForm({
  client,
  attempt,
  initialValue,
  occurredAt = null,
  valueLabel,
  submitLabel,
  onChanged,
  onSaved,
  onPendingChange,
}: Readonly<{
  client: LegivumApiClient;
  attempt: ReadingAttempt;
  initialValue?: number | string | undefined;
  occurredAt?: string | null;
  valueLabel: string;
  submitLabel: string;
  onChanged: () => Promise<void>;
  onSaved?: () => void;
  onPendingChange?: (pending: boolean) => void;
}>) {
  const { t } = useTranslation();
  const [unit, setUnit] = useState<ProgressUnit>(
    attempt.latestProgress?.unit ?? "Page",
  );
  const [value, setValue] = useState(
    initialValue === undefined ? "" : String(initialValue),
  );
  const [pending, setPending] = useState(false);
  const [message, setMessage] = useState<string | null>(null);

  const save = async () => {
    const numericValue = Number(value);
    if (!progressValueIsValid(unit, numericValue)) {
      setMessage(t("reading.progress.invalid"));
      return;
    }

    setPending(true);
    onPendingChange?.(true);
    setMessage(null);
    const outcome = await appendReadingProgress(
      client,
      attempt.id,
      attempt.revision,
      unit,
      numericValue,
      occurredAt,
    );
    if (outcome.kind === "ok") {
      setValue("");
      await onChanged();
      setMessage(t("reading.progress.saved"));
      setPending(false);
      onPendingChange?.(false);
      onSaved?.();
      return;
    } else if (outcome.kind !== "unauthorized") {
      if (outcome.kind === "conflict") await onChanged();
      setMessage(
        outcome.kind === "conflict"
          ? t("reading.mutation.conflict")
          : outcome.kind === "invalid"
            ? t("reading.progress.invalid")
            : t("reading.mutation.error"),
      );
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
      <fieldset disabled={pending} className="contents">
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
      {message === null ? null : (
        <p role="status" className="mt-3 text-xs leading-5 text-muted">
          {message}
        </p>
      )}
    </form>
  );
}

function progressValueIsValid(unit: ProgressUnit, value: number): boolean {
  if (!Number.isFinite(value) || value < 0) return false;
  if (unit === "Percent") {
    return value <= 100 && Number.isInteger(value * 1_000);
  }
  return Number.isInteger(value) && value <= 100_000_000;
}
