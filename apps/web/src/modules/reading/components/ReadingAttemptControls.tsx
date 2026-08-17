import { useState } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import {
  appendReadingProgress,
  changeReadingStatus,
  type ProgressUnit,
  type ReadingAttempt,
  type ReadingStatus,
} from "../api/readingApi";

const inputClass =
  "min-h-11 rounded-xl border border-line bg-canvas px-3 text-ink shadow-inner focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand";

export function ReadingAttemptControls({
  client,
  attempt,
  onChanged,
}: Readonly<{
  client: LegivumApiClient;
  attempt: ReadingAttempt;
  onChanged: () => Promise<void>;
}>) {
  const { t } = useTranslation();
  const [unit, setUnit] = useState<ProgressUnit>(
    attempt.latestProgress?.unit ?? "Page",
  );
  const [value, setValue] = useState("");
  const [pending, setPending] = useState(false);
  const [message, setMessage] = useState<string | null>(null);
  const isOpen = attempt.status === "Reading" || attempt.status === "Paused";

  const saveProgress = async () => {
    const numericValue = Number(value);
    if (!progressValueIsValid(unit, numericValue)) {
      setMessage(t("reading.progress.invalid"));
      return;
    }
    setPending(true);
    setMessage(null);
    const outcome = await appendReadingProgress(
      client,
      attempt.id,
      attempt.revision,
      unit,
      numericValue,
    );
    if (outcome.kind === "ok") {
      setValue("");
      await onChanged();
      setMessage(t("reading.progress.saved"));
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
  };

  const setStatus = async (status: ReadingStatus) => {
    setPending(true);
    setMessage(null);
    const outcome = await changeReadingStatus(
      client,
      attempt.id,
      attempt.revision,
      status,
    );
    if (outcome.kind === "ok") {
      await onChanged();
    } else if (outcome.kind !== "unauthorized") {
      if (outcome.kind === "conflict") await onChanged();
      setMessage(
        outcome.kind === "conflict"
          ? t("reading.mutation.conflict")
          : t("reading.mutation.error"),
      );
    }
    setPending(false);
  };

  if (!isOpen) return null;

  return (
    <div className="mt-5 border-t border-line pt-5">
      <form
        onSubmit={(event) => {
          event.preventDefault();
          void saveProgress();
        }}
      >
        <div className="grid grid-cols-[minmax(0,1fr)_minmax(7rem,auto)] gap-2">
          <label className="text-xs font-semibold text-muted">
            {t("reading.progress.value")}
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
          disabled={pending}
          className="mt-3 inline-flex min-h-10 items-center rounded-full bg-brand px-5 text-xs font-bold text-brand-contrast focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand disabled:opacity-70"
        >
          {pending ? t("reading.saving") : t("reading.progress.save")}
        </button>
      </form>
      <div className="mt-4 flex flex-wrap gap-2">
        {attempt.status === "Reading" ? (
          <StatusButton
            disabled={pending}
            onClick={() => {
              void setStatus("Paused");
            }}
          >
            {t("reading.actions.pause")}
          </StatusButton>
        ) : (
          <StatusButton
            disabled={pending}
            onClick={() => {
              void setStatus("Reading");
            }}
          >
            {t("reading.actions.resume")}
          </StatusButton>
        )}
        <StatusButton
          disabled={pending}
          onClick={() => {
            void setStatus("Completed");
          }}
        >
          {t("reading.actions.complete")}
        </StatusButton>
        <StatusButton
          disabled={pending}
          onClick={() => {
            void setStatus("Abandoned");
          }}
        >
          {t("reading.actions.abandon")}
        </StatusButton>
      </div>
      {message === null ? null : (
        <p role="status" className="mt-3 text-xs leading-5 text-muted">
          {message}
        </p>
      )}
    </div>
  );
}

function progressValueIsValid(unit: ProgressUnit, value: number): boolean {
  if (!Number.isFinite(value) || value < 0) return false;
  if (unit === "Percent") {
    return value <= 100 && Number.isInteger(value * 1_000);
  }
  return Number.isInteger(value) && value <= 100_000_000;
}

function StatusButton({
  children,
  disabled,
  onClick,
}: Readonly<{
  children: React.ReactNode;
  disabled: boolean;
  onClick: () => void;
}>) {
  return (
    <button
      type="button"
      disabled={disabled}
      onClick={onClick}
      className="inline-flex min-h-10 items-center rounded-full border border-line bg-paper px-4 text-xs font-bold text-ink focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand disabled:opacity-70"
    >
      {children}
    </button>
  );
}
