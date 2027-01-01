import { useCallback, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import { useServerLayer } from "../../../local/layer/serverLayerContext";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { getYearlyGoal, type YearlyGoal } from "../api/readingGoalApi";
import { goalYears } from "../state/goalYears";
import { ReadingGoalDialog } from "./ReadingGoalDialog";

// How many books the reader wants to finish this year and how far they are. In
// December the coming year is there too, so its goal can be set in time.
export function ReadingGoals({
  client,
}: Readonly<{ client: LegivumApiClient }>) {
  const { t } = useTranslation();
  const { decisions } = useServerLayer();
  const [years] = useState(() => goalYears(new Date()));
  const [goals, setGoals] = useState<readonly YearlyGoal[]>([]);
  const [editing, setEditing] = useState<YearlyGoal | null>(null);
  const requestVersion = useRef(0);

  const load = useCallback(async () => {
    const version = ++requestVersion.current;
    const loaded = await Promise.all(
      years.map((year) => getYearlyGoal(client, year)),
    );
    if (version !== requestVersion.current) return;
    setGoals(loaded.filter((goal) => goal !== null));
  }, [client, years]);

  useEffect(() => {
    queueMicrotask(() => void load());
    return () => {
      requestVersion.current += 1;
    };
  }, [decisions, load]);

  // A goal is an extra: without an answer the page simply goes without it.
  if (goals.length === 0) return null;
  return (
    <section className="section" aria-labelledby="reading-goals-title">
      <div className="section__head">
        <h2 id="reading-goals-title" className="t-h2">
          {t("goals.title")}
        </h2>
      </div>
      <ul className="item-list">
        {goals.map((goal) => (
          <li key={goal.year} className="py-3">
            <GoalRow
              goal={goal}
              isCurrent={goal.year === years[0]}
              onEdit={() => {
                setEditing(goal);
              }}
            />
          </li>
        ))}
      </ul>
      {editing === null ? null : (
        <ReadingGoalDialog
          client={client}
          goal={editing}
          onClose={() => {
            setEditing(null);
          }}
          onChanged={() => {
            setEditing(null);
            void load();
          }}
          onOutdated={load}
        />
      )}
    </section>
  );
}

function GoalRow({
  goal: { year, targetBooks, finishedBooks },
  isCurrent,
  onEdit,
}: Readonly<{ goal: YearlyGoal; isCurrent: boolean; onEdit: () => void }>) {
  const { t } = useTranslation();
  const left = targetBooks === null ? 0 : targetBooks - finishedBooks;
  return (
    <div className="grid gap-2">
      <div className="flex items-center justify-between gap-4">
        <div className="min-w-0">
          <p className="font-semibold">
            {targetBooks === null
              ? t("goals.none", { year })
              : t("goals.progress", {
                  year,
                  finished: finishedBooks,
                  count: targetBooks,
                })}
          </p>
          <p className="t-small t-muted">
            {targetBooks === null
              ? isCurrent && finishedBooks > 0
                ? t("goals.finished", { count: finishedBooks })
                : t("goals.invite")
              : left > 0
                ? t("goals.left", { count: left })
                : t("goals.reached")}
          </p>
        </div>
        <button
          type="button"
          className="btn btn--secondary btn--sm flex-none"
          aria-label={t(
            targetBooks === null ? "goals.setYear" : "goals.changeYear",
            { year },
          )}
          onClick={onEdit}
        >
          {targetBooks === null ? t("goals.set") : t("goals.change")}
        </button>
      </div>
      {targetBooks === null ? null : (
        // The sentence above says the same.
        <div className="progress" aria-hidden="true">
          <span
            style={{
              width: `${String(Math.min(100, (finishedBooks / targetBooks) * 100))}%`,
            }}
          />
        </div>
      )}
    </div>
  );
}
