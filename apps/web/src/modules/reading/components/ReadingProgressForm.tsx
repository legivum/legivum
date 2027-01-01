import { useState } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import {
  saveReadingProgress,
  type ProgressUnit,
  type ReadingAttempt,
} from "../api/readingApi";
import { progressValueIsValid } from "../state/progressValue";

export function ReadingProgressForm({
  client,
  attempt,
  valueLabel,
  submitLabel,
  onChanged,
}: Readonly<{
  client: LegivumApiClient;
  attempt: ReadingAttempt;
  valueLabel: string;
  submitLabel: string;
  onChanged: () => Promise<void>;
}>) {
  const { t } = useTranslation();
  const [unit, setUnit] = useState<ProgressUnit>(
    attempt.latestProgress?.unit ?? "Page",
  );
  const [value, setValue] = useState("");
  const [pending, setPending] = useState(false);
  const [message, setMessage] = useState<string | null>(null);

  const save = async () => {
    const numericValue = Number(value);
    if (!progressValueIsValid(unit, numericValue)) {
      setMessage(t("reading.progress.invalid"));
      return;
    }
    setPending(true);
    setMessage(null);
    const outcome = await saveReadingProgress(client, {
      readingAttemptId: attempt.id,
      expectedRevision: attempt.revision,
      unit,
      value: numericValue,
      observedAt: null,
    });
    if (outcome === "saved") setValue("");
    // What somebody else wrote meanwhile is shown, and the value stays typed.
    if (outcome !== "not-saved") await onChanged();
    setMessage(
      t(
        outcome === "saved"
          ? "reading.progress.saved"
          : outcome === "overtaken"
            ? "reading.progress.overtaken"
            : "reading.progress.notSaved",
      ),
    );
    setPending(false);
  };

  return (
    <form
      onSubmit={(event) => {
        event.preventDefault();
        void save();
      }}
    >
      <fieldset disabled={pending} className="contents">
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
      {message === null ? null : (
        <p role="status" className="status-text mt-3">
          {message}
        </p>
      )}
    </form>
  );
}
