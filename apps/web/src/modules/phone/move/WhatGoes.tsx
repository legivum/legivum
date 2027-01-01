import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";

import type { LocalBackend } from "../../../local/localBackend";
import { countOnPhone } from "../../../local/move/moveComparison";
import type {
  GoalQuestion,
  Mover,
  MoveServer,
} from "../../../local/move/mover";
import { useLocalDataStore } from "../../../offline/offlineDataContext";
import { GoalQuestions, type GoalChoices } from "./GoalQuestions";

/** Second page: how much of everything goes, and what does not. */
export function WhatGoes({
  backend,
  mover,
  server,
  onBack,
}: Readonly<{
  backend: LocalBackend;
  mover: Mover;
  server: MoveServer;
  onBack: () => void;
}>) {
  const { t } = useTranslation();
  const { store } = useLocalDataStore();
  const [questions, setQuestions] = useState<readonly GoalQuestion[] | null>(
    null,
  );
  const [failed, setFailed] = useState(false);
  const [round, setRound] = useState(0);
  const [choices, setChoices] = useState<GoalChoices>({});
  const [drafts, setDrafts] = useState(0);
  const [pending, setPending] = useState(false);
  const isReading = mover.timerRuns();

  useEffect(() => {
    let active = true;
    mover.goalQuestions(server, {}).then(
      (asked) => {
        if (active) setQuestions(asked);
      },
      () => {
        if (active) setFailed(true);
      },
    );
    return () => {
      active = false;
    };
  }, [mover, server, round]);
  useEffect(() => {
    let active = true;
    store?.countUnsyncedInput().then(
      (count) => {
        if (active) setDrafts(count);
      },
      () => undefined,
    );
    return () => {
      active = false;
    };
  }, [store]);

  const isDecided =
    questions?.every(({ year }) => choices[String(year)] !== undefined) ===
    true;
  return (
    <>
      <div className="panel">
        <table className="counts">
          <caption className="sr-only">{t("phone.move.what.subtitle")}</caption>
          <tbody>
            {countOnPhone(backend.data).map(({ what, count }) => (
              <tr key={what}>
                <th scope="row">{t(`phone.move.kinds.${what}`)}</th>
                <td>{count}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <ul className="mt-5 grid list-disc gap-2 ps-5">
        <li>
          {t("phone.move.what.libraries", {
            count: backend.counts.libraries,
            names: backend.data
              .all("library")
              .map(({ name }) => name)
              .join(", "),
          })}
        </li>
        <li>{t("phone.move.what.untouched")}</li>
        <li>{t("phone.move.what.list")}</li>
        <li>{t("phone.move.what.stays")}</li>
      </ul>
      {drafts > 0 ? (
        <p className="notice notice--warn mt-5 mb-0">
          <span>{t("phone.move.what.drafts", { count: drafts })}</span>
        </p>
      ) : null}
      {isReading ? (
        <p className="notice notice--warn mt-5 mb-0">
          <span>{t("phone.move.timer")}</span>
        </p>
      ) : null}
      {failed ? (
        <div role="alert" className="notice notice--error mt-5">
          <span>{t("phone.move.server.failed.unreachable")}</span>
          <button
            type="button"
            className="btn btn--secondary btn--sm"
            onClick={() => {
              setFailed(false);
              setRound(round + 1);
            }}
          >
            {t("phone.move.again")}
          </button>
        </div>
      ) : null}
      <GoalQuestions
        questions={questions ?? []}
        choices={choices}
        onChoose={setChoices}
      />
      <div className="mt-6 grid gap-3">
        <button
          type="button"
          className="btn btn--primary btn--block"
          disabled={!isDecided || isReading || pending}
          onClick={() => {
            setPending(true);
            void mover.start(server, choices);
          }}
        >
          {t("phone.move.what.start")}
        </button>
        <button
          type="button"
          className="btn btn--ghost btn--block"
          disabled={pending}
          onClick={onBack}
        >
          {t("phone.move.back")}
        </button>
      </div>
    </>
  );
}
