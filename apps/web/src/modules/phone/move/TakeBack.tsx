import { useState } from "react";
import { useTranslation } from "react-i18next";

import type { MoveAccess } from "../../../local/move/moveContext";
import type { Mover } from "../../../local/move/mover";
import type { TakeBackPlan } from "../../../local/move/takeBack";
import { Dialog } from "../../../shared/ui/Dialog";
import { useToast } from "../../../shared/ui/toastContext";

const KINDS = [
  "books",
  "photos",
  "places",
  "readings",
  "sessions",
  "ratings",
  "notes",
  "toRead",
] as const;

/** Says first what goes from the server and what stays there. */
export function TakeBack({
  mover,
  access,
}: Readonly<{ mover: Mover; access: MoveAccess }>) {
  const { t } = useTranslation();
  const notify = useToast();
  const [state, setState] = useState<
    "idle" | "looking" | "failed" | "working" | TakeBackPlan
  >("idle");
  const plan = typeof state === "string" ? null : state;

  const look = async () => {
    setState("looking");
    try {
      setState(await mover.planTakeBack());
    } catch {
      setState("failed");
    }
  };
  const takeBack = async (known: TakeBackPlan) => {
    setState("working");
    try {
      const { stays, keptCount } = await mover.takeBack(known);
      notify(
        stays.length === 0
          ? t("phone.move.takeBack.done")
          : t("phone.move.takeBack.doneExcept", {
              names: stays.map(({ name }) => name).join(", "),
              books: t("phone.books", { count: keptCount }),
            }),
      );
      await access.leave().catch(() => undefined);
    } catch {
      setState("failed");
    }
  };

  const outcomes = plan?.libraries.map(({ outcome }) => outcome) ?? [];
  const kept = outcomes.flatMap((outcome) => outcome.kept);
  const keptCount = outcomes.reduce(
    (sum, outcome) => sum + Number(outcome.keptCount),
    0,
  );
  return (
    <>
      {state === "failed" ? (
        <p role="alert" className="notice notice--error mt-4 mb-0">
          <span>{t("phone.move.takeBack.failed")}</span>
        </p>
      ) : null}
      <button
        type="button"
        className="btn btn--secondary btn--block mt-3"
        disabled={state === "looking" || state === "working"}
        onClick={() => void look()}
      >
        {t(
          state === "looking"
            ? "phone.move.takeBack.looking"
            : mover.move?.state === "copying"
              ? "phone.move.takeBack.open"
              : "phone.move.takeBack.openDone",
        )}
      </button>
      {plan === null ? null : (
        <Dialog
          title={t("phone.move.takeBack.title")}
          onClose={() => {
            setState("idle");
          }}
        >
          <div className="stack">
            <p className="m-0">{t("phone.move.takeBack.what")}</p>
            <table className="counts">
              <tbody>
                {KINDS.map((what) => ({
                  what,
                  count: outcomes.reduce(
                    (sum, { removes }) => sum + Number(removes[what]),
                    0,
                  ),
                }))
                  .filter(({ count }) => count > 0)
                  .map(({ what, count }) => (
                    <tr key={what}>
                      <th scope="row">{t(`phone.move.kinds.${what}`)}</th>
                      <td>{count}</td>
                    </tr>
                  ))}
              </tbody>
            </table>
            {plan.loose.length === 0 ? null : (
              <p className="m-0">{t("phone.move.takeBack.loose")}</p>
            )}
            {outcomes.some(({ removesLibrary }) => !removesLibrary) ? (
              <div className="notice notice--warn">
                <span>
                  {t("phone.move.takeBack.stays", { count: keptCount })}
                </span>
                {kept.length === 0 ? null : (
                  <span>
                    {kept
                      .slice(0, 8)
                      .map(({ title }) => title)
                      .join(", ")}
                    {keptCount > 8 ? "…" : ""}
                  </span>
                )}
              </div>
            ) : null}
            <div className="flex flex-wrap justify-end gap-3">
              <button
                type="button"
                className="btn btn--secondary"
                onClick={() => {
                  setState("idle");
                }}
              >
                {t("phone.restore.cancel")}
              </button>
              <button
                type="button"
                className="btn btn--danger"
                onClick={() => void takeBack(plan)}
              >
                {t("phone.move.takeBack.confirm")}
              </button>
            </div>
          </div>
        </Dialog>
      )}
    </>
  );
}
