import { useId, useState, type SyntheticEvent } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { Dialog } from "../../../shared/ui/Dialog";
import {
  removeYearlyGoal,
  setYearlyGoal,
  type GoalChangeOutcome,
  type YearlyGoal,
} from "../api/readingGoalApi";

const MAXIMUM = 1000;

export function ReadingGoalDialog({
  client,
  goal,
  onClose,
  onChanged,
  onOutdated,
}: Readonly<{
  client: LegivumApiClient;
  goal: YearlyGoal;
  onClose: () => void;
  onChanged: () => void;
  /** The goal changed on another device; the page reads it again. */
  onOutdated: () => Promise<void>;
}>) {
  const { t } = useTranslation();
  const id = useId();
  const [target, setTarget] = useState(String(goal.targetBooks ?? ""));
  const [pending, setPending] = useState(false);
  const [failure, setFailure] = useState<GoalChangeOutcome | null>(null);

  async function run(change: () => Promise<GoalChangeOutcome>) {
    setPending(true);
    setFailure(null);
    const outcome = await change();
    if (outcome === "ok") {
      onChanged();
      return;
    }
    if (outcome === "conflict") await onOutdated();
    setPending(false);
    setFailure(outcome);
  }

  const submit = (event: SyntheticEvent<HTMLFormElement>) => {
    event.preventDefault();
    const books = Number(target);
    if (!Number.isInteger(books) || books < 1 || books > MAXIMUM) {
      setFailure("invalid");
      return;
    }
    void run(() => setYearlyGoal(client, goal, books));
  };

  return (
    <Dialog
      title={t("goals.dialogTitle", { year: goal.year })}
      onClose={onClose}
      closeDisabled={pending}
    >
      <form className="stack" noValidate onSubmit={submit}>
        <div className="field">
          <label className="field__label" htmlFor={id}>
            {t("goals.target")}
          </label>
          <input
            id={id}
            className="input"
            type="number"
            inputMode="numeric"
            min={1}
            max={MAXIMUM}
            step={1}
            required
            aria-describedby={`${id}-hint`}
            aria-invalid={failure === "invalid"}
            value={target}
            onChange={(event) => {
              setTarget(event.target.value);
              setFailure(null);
            }}
          />
          <p id={`${id}-hint`} className="field__hint">
            {t("goals.hint")}
          </p>
        </div>
        {failure === null ? null : (
          <p role="alert" className="notice notice--error">
            {failure === "invalid"
              ? t("goals.invalid", { maximum: MAXIMUM })
              : failure === "conflict"
                ? t("goals.conflict")
                : t("goals.failed")}
          </p>
        )}
        <div className="flex flex-wrap items-center gap-2">
          <button
            type="submit"
            className="btn btn--primary"
            disabled={pending || failure === "conflict"}
          >
            {pending ? t("goals.saving") : t("goals.save")}
          </button>
          {goal.targetBooks === null ? null : (
            <button
              type="button"
              className="btn btn--ghost"
              disabled={pending || failure === "conflict"}
              onClick={() => void run(() => removeYearlyGoal(client, goal))}
            >
              {t("goals.remove")}
            </button>
          )}
        </div>
      </form>
    </Dialog>
  );
}
