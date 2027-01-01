import { useState } from "react";
import { useTranslation } from "react-i18next";
import { Link } from "react-router";

import type { LocalBackend } from "../../../local/localBackend";
import type { MoveAccess } from "../../../local/move/moveContext";
import type { Mover, MoveState } from "../../../local/move/mover";
import { PageHeader } from "../../../shared/ui/PageHeader";
import { Compared } from "./Compared";
import { GoalQuestions, type GoalChoices } from "./GoalQuestions";
import { TakeBack } from "./TakeBack";

/** Third and fourth page: copying, and what came of it. */
export function Copying({
  backend,
  mover,
  state,
  access,
}: Readonly<{
  backend: LocalBackend;
  mover: Mover;
  state: MoveState;
  access: MoveAccess;
}>) {
  const { t } = useTranslation();
  const { phase } = state;
  const isHalfBack = mover.move?.state === "taking-back";
  const title = isHalfBack
    ? "half"
    : phase.kind === "compared"
      ? phase.comparison.missing.length === 0
        ? "equal"
        : "unequal"
      : phase.kind;
  if (title === "none") return null;
  return (
    <section className="page page--narrow">
      <PageHeader
        title={t(`phone.move.phases.${title}.title`)}
        meta={t(`phone.move.phases.${title}.text`, {
          name: mover.move?.username ?? "",
        })}
      />
      {phase.kind === "compared" ? (
        <Compared
          backend={backend}
          mover={mover}
          comparison={phase.comparison}
        />
      ) : isHalfBack ? null : (
        <>
          <Bar
            label={t("phone.move.bars.records")}
            done={state.records.done}
            all={state.records.all}
          />
          {state.photos.all === 0 ? null : (
            <Bar
              label={t("phone.move.bars.photos")}
              done={state.photos.done}
              all={state.photos.all}
            />
          )}
          <Now mover={mover} state={state} access={access} />
        </>
      )}
      {phase.kind === "taking-back" ? null : (
        <TakeBack mover={mover} access={access} />
      )}
      <Link to="/" className="btn btn--ghost btn--block mt-3">
        {t("phone.server.back")}
      </Link>
    </section>
  );
}

function Bar({
  label,
  done,
  all,
}: Readonly<{ label: string; done: number; all: number }>) {
  const percent = all === 0 ? 0 : (done / all) * 100;
  return (
    <div className="panel mb-4">
      <p className="t-h3 m-0">{label}</p>
      <div
        role="progressbar"
        aria-label={label}
        aria-valuemin={0}
        aria-valuemax={all}
        aria-valuenow={done}
        className="progress mt-3"
      >
        <span style={{ width: `${percent.toString()}%` }} />
      </div>
      <p className="status-text mt-2">
        {done} / {all}
      </p>
    </div>
  );
}

/** What can be done while it does not go on by itself. */
function Now({
  mover,
  state: { phase },
  access,
}: Readonly<{ mover: Mover; state: MoveState; access: MoveAccess }>) {
  const { t } = useTranslation();
  const [choices, setChoices] = useState<GoalChoices>({});
  const [pending, setPending] = useState(false);
  const goOn = (
    <button
      type="button"
      className="btn btn--primary btn--block"
      onClick={mover.goOn}
    >
      {t("phone.move.goOn")}
    </button>
  );
  const stop = (
    <button
      type="button"
      className="btn btn--secondary btn--block"
      disabled={pending}
      onClick={() => {
        setPending(true);
        void mover.stop().finally(() => {
          setPending(false);
        });
      }}
    >
      {t("phone.move.stop")}
    </button>
  );
  switch (phase.kind) {
    case "copying":
      return (
        <>
          <p className="notice mb-4" role="status">
            <span>{t("phone.move.held")}</span>
            <span>{t("phone.move.keepOpen")}</span>
          </p>
          {stop}
        </>
      );
    case "waiting":
      return (
        <div className="grid gap-3">
          {goOn}
          {stop}
        </div>
      );
    case "stopped":
    case "timer":
    case "failed":
      return goOn;
    case "signed-out":
    case "other-account":
      return (
        <button
          type="button"
          className="btn btn--primary btn--block"
          disabled={pending}
          onClick={() => {
            setPending(true);
            void access
              .signIn()
              .then(
                (found) => {
                  if (typeof found !== "string") mover.reconnect();
                },
                () => undefined,
              )
              .finally(() => {
                setPending(false);
              });
          }}
        >
          {t("phone.move.server.signIn")}
        </button>
      );
    case "goals":
      return (
        <>
          <GoalQuestions
            questions={phase.questions}
            choices={choices}
            onChoose={setChoices}
          />
          <button
            type="button"
            className="btn btn--primary btn--block mt-4"
            disabled={
              !phase.questions.every(
                ({ year }) => choices[String(year)] !== undefined,
              )
            }
            onClick={() => void mover.decideGoals(choices)}
          >
            {t("phone.move.goOn")}
          </button>
        </>
      );
    default:
      return null;
  }
}
