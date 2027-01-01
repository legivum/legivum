import { useState } from "react";
import { useTranslation } from "react-i18next";
import { Link, useLocation } from "react-router";

import type { LocalBackend } from "../../../local/localBackend";
import {
  useKeptCopy,
  useMove,
  useMoveState,
} from "../../../local/move/moveContext";
import type { MovePhase } from "../../../local/move/mover";
import { Dialog } from "../../../shared/ui/Dialog";

const KEEP_LONGER = 30 * 24 * 60 * 60 * 1000;
type Said = Exclude<MovePhase["kind"], "none">;

/** What every page of a phone has to say about moving to a server. */
export function PhoneNotices() {
  const keptCopy = useKeptCopy();
  return keptCopy === null ? (
    <MoveNotice />
  ) : (
    <KeptCopyNotice backend={keptCopy} />
  );
}

const wrapped =
  "mx-auto mt-4 w-[min(100%,var(--page-max))] pr-[var(--edge-right)] pl-[var(--edge-left)]";

function MoveNotice() {
  const { t } = useTranslation();
  const { pathname } = useLocation();
  const state = useMoveState(useMove()?.mover ?? null);
  const kind = state?.phase.kind ?? "none";
  if (state === null || kind === "none" || pathname === "/move") return null;
  const { done, all } = {
    done: state.records.done + state.photos.done,
    all: state.records.all + state.photos.all,
  };
  return (
    <div className={wrapped}>
      <div
        className={
          kind === "copying" || kind === "comparing" || kind === "compared"
            ? "notice"
            : "notice notice--warn"
        }
        role="status"
      >
        <span>
          {t(`phone.move.notice.${kind satisfies Said}`, { done, all })}
        </span>
        <Link to="/move" className="btn btn--secondary btn--sm">
          {t("phone.move.notice.open")}
        </Link>
      </div>
    </div>
  );
}

/** The old copy goes only when the person says so, and not before its time. */
function KeptCopyNotice({ backend }: Readonly<{ backend: LocalBackend }>) {
  const { t, i18n } = useTranslation();
  const [now] = useState(() => Date.now());
  const [answer, setAnswer] = useState<"asking" | "done" | null>(null);
  const [failed, setFailed] = useState(false);
  const moved = backend.profile?.moved;
  if (
    moved === undefined ||
    answer === "done" ||
    now < Date.parse(moved.keepUntil)
  )
    return null;
  const act = (work: Promise<void>) => {
    setFailed(false);
    work.then(
      () => {
        setAnswer("done");
      },
      () => {
        setFailed(true);
      },
    );
  };
  return (
    <div className={wrapped}>
      <div className="notice" role="status">
        <span>
          {t("phone.move.old.text", {
            date: new Intl.DateTimeFormat(i18n.language, {
              dateStyle: "long",
            }).format(new Date(moved.at)),
            books: t("phone.books", { count: backend.counts.books }),
          })}
        </span>
        <span className="flex flex-wrap gap-2">
          <button
            type="button"
            className="btn btn--secondary btn--sm"
            onClick={() => {
              setAnswer("asking");
            }}
          >
            {t("phone.move.old.remove")}
          </button>
          <button
            type="button"
            className="btn btn--ghost btn--sm"
            onClick={() => {
              act(
                backend.keepCopyUntil(
                  new Date(Date.now() + KEEP_LONGER).toISOString(),
                ),
              );
            }}
          >
            {t("phone.move.old.keep")}
          </button>
        </span>
      </div>
      {answer === "asking" ? (
        <Dialog
          title={t("phone.move.old.title")}
          onClose={() => {
            setAnswer(null);
          }}
        >
          <div className="stack">
            {failed ? (
              <p role="alert" className="notice notice--error m-0">
                <span>{t("phone.move.old.failed")}</span>
              </p>
            ) : null}
            <p className="m-0">{t("phone.move.old.sure")}</p>
            <div className="flex flex-wrap justify-end gap-3">
              <button
                type="button"
                className="btn btn--secondary"
                onClick={() => {
                  setAnswer(null);
                }}
              >
                {t("phone.restore.cancel")}
              </button>
              <button
                type="button"
                className="btn btn--danger"
                onClick={() => {
                  act(backend.forget());
                }}
              >
                {t("phone.move.old.confirm")}
              </button>
            </div>
          </div>
        </Dialog>
      ) : null}
    </div>
  );
}
