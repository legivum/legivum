import { useState } from "react";
import { useTranslation } from "react-i18next";

import type { LocalBackend } from "../../../local/localBackend";
import type { Comparison } from "../../../local/move/moveComparison";
import type { Mover } from "../../../local/move/mover";

const SHOWN = 8;

/** Fourth page: both sides beside each other, and only then the change over. */
export function Compared({
  backend,
  mover,
  comparison,
}: Readonly<{
  backend: LocalBackend;
  mover: Mover;
  comparison: Comparison;
}>) {
  const { t } = useTranslation();
  const [pending, setPending] = useState(false);
  const [failed, setFailed] = useState(false);
  const { rows, missing, theirs, lostPhotos } = comparison;
  const isNew = mover.hasMoreToSend;
  const titles = [...new Set(missing.map(({ title }) => title))].filter(
    (title) => title !== "",
  );

  const change = async () => {
    setPending(true);
    setFailed(false);
    try {
      if (await mover.switchOver()) {
        // Every screen read the phone's own books, so the app begins anew.
        window.location.assign("/");
        return;
      }
    } catch {
      // Nothing changed; the message says so.
    }
    setFailed(true);
    setPending(false);
  };

  return (
    <>
      <div className="panel">
        <table className="counts">
          <thead>
            <tr>
              <td />
              <th scope="col">{t("phone.move.compared.phone")}</th>
              <th scope="col">{t("phone.move.compared.server")}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map(({ what, phone, server, isRight }) => (
              <tr key={what}>
                <th scope="row">{t(`phone.move.kinds.${what}`)}</th>
                <td>{phone}</td>
                <td className={isRight ? "counts__right" : "counts__wrong"}>
                  {server}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <p className="field__hint mt-3">{t("phone.move.compared.photos")}</p>
      {theirs.length > 0 ? (
        <p className="notice mt-4 mb-0">
          <span>
            {t("phone.move.compared.theirs", { count: theirs.length })}
          </span>
        </p>
      ) : null}
      {lostPhotos > 0 ? (
        <p className="notice notice--warn mt-4 mb-0">
          <span>{t("phone.move.compared.lost", { count: lostPhotos })}</span>
        </p>
      ) : null}
      {failed ? (
        <p role="alert" className="notice notice--error mt-4 mb-0">
          <span>{t("phone.move.compared.failed")}</span>
        </p>
      ) : null}
      {missing.length > 0 ? (
        <>
          <div className="notice notice--warn mt-4">
            <span>
              {t("phone.move.compared.missing", { count: missing.length })}
            </span>
            {titles.length === 0 ? null : (
              <span>
                {titles.slice(0, SHOWN).join(", ")}
                {titles.length > SHOWN ? "…" : ""}
              </span>
            )}
          </div>
          <button
            type="button"
            className="btn btn--primary btn--block mt-5"
            onClick={() => void mover.sendMissing(comparison)}
          >
            {t("phone.move.compared.again")}
          </button>
        </>
      ) : isNew ? (
        <>
          <p className="notice notice--warn mt-4 mb-0">
            <span>{t("phone.move.compared.new")}</span>
          </p>
          <button
            type="button"
            className="btn btn--primary btn--block mt-5"
            onClick={mover.goOn}
          >
            {t("phone.move.compared.sendNew")}
          </button>
        </>
      ) : (
        <>
          <button
            type="button"
            className="btn btn--primary btn--block mt-5"
            disabled={pending || mover.timerRuns()}
            onClick={() => void change()}
          >
            {t("phone.move.compared.switch")}
          </button>
          <p className="field__hint mt-2">
            {mover.timerRuns()
              ? t("phone.move.timer")
              : t("phone.move.compared.old", {
                  books: t("phone.books", { count: backend.counts.books }),
                })}
          </p>
        </>
      )}
    </>
  );
}
