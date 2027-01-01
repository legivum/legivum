import { useTranslation } from "react-i18next";

import type { GoalQuestion } from "../../../local/move/mover";

export type GoalChoices = Readonly<Record<string, "phone" | "server">>;

/** There is one goal for a year, so the person says which of two it is. */
export function GoalQuestions({
  questions,
  choices,
  onChoose,
}: Readonly<{
  questions: readonly GoalQuestion[];
  choices: GoalChoices;
  onChoose: (choices: GoalChoices) => void;
}>) {
  const { t } = useTranslation();
  return questions.map(({ year, phone, server }) => (
    <div
      key={year}
      role="radiogroup"
      aria-labelledby={`goal-title-${year.toString()}`}
      className="panel mt-5"
    >
      <h2 id={`goal-title-${year.toString()}`} className="t-h3">
        {t("phone.move.goal.title", { year })}
      </h2>
      <p className="mt-2 mb-3">{t("phone.move.goal.text")}</p>
      {(["server", "phone"] as const).map((side) => (
        <label key={side} className="choice">
          <input
            type="radio"
            name={`goal-${year.toString()}`}
            checked={choices[String(year)] === side}
            onChange={() => {
              onChoose({ ...choices, [String(year)]: side });
            }}
          />
          <span>
            {t(`phone.move.goal.${side}`, {
              count: side === "phone" ? phone : server,
            })}
          </span>
        </label>
      ))}
    </div>
  ));
}
