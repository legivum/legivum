import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";

import type { ServerLayer, WaitingChange } from "../../local/layer/serverLayer";
import { useServerLayer } from "../../local/layer/serverLayerContext";
import { useIsOffline } from "../../offline";
import { Dialog } from "../../shared/ui/Dialog";

const A_DAY = 24 * 60 * 60_000;
/** With a connection, what waited for days is given this long to go. */
const A_MOMENT = 20_000;

/**
 * Speaks up only when somebody has to know: a change was not taken, or it
 * waits for long although there is a connection. Everything else is in the
 * window behind the account menu.
 */
export function SyncNotice({
  patience = A_MOMENT,
}: Readonly<{ patience?: number }>) {
  const { t } = useTranslation();
  const { layer, waiting } = useServerLayer();
  const isOffline = useIsOffline();
  const [isOpen, setIsOpen] = useState(false);
  const [now, setNow] = useState<number | null>(null);
  const mayBeLate =
    !isOffline && waiting.some(({ state }) => state === "waiting");
  useEffect(() => {
    if (!mayBeLate) return;
    const timer = window.setInterval(() => {
      setNow(Date.now());
    }, patience);
    return () => {
      window.clearInterval(timer);
      setNow(null);
    };
  }, [mayBeLate, patience]);

  if (layer === null) return null;
  const refused = waiting.filter(({ isRefused }) => isRefused).length;
  const twice =
    waiting.filter(({ state }) => state === "conflict").length - refused;
  const late =
    now === null
      ? 0
      : waiting.filter(
          ({ state, createdAt }) =>
            state === "waiting" && now - Date.parse(createdAt) > A_DAY,
        ).length;
  const needsAnswer = refused + twice > 0;
  const words = [
    refused > 0 ? t("waiting.refused", { count: refused }) : null,
    twice > 0 ? t("waiting.twice", { count: twice }) : null,
    !needsAnswer && late > 0 ? t("waiting.late", { count: late }) : null,
  ].filter((text) => text !== null);
  // The window stays open while the last of them is settled in it.
  if (words.length === 0 && !isOpen) return null;
  return (
    <div className="mx-auto mt-4 w-[min(100%,var(--page-max))] pr-[var(--edge-right)] pl-[var(--edge-left)]">
      {words.length === 0 ? null : (
        <div
          className={needsAnswer ? "notice notice--warn" : "notice"}
          role="status"
        >
          <span>{words.join(" ")}</span>
          <button
            type="button"
            className="btn btn--secondary btn--sm"
            onClick={() => {
              setIsOpen(true);
            }}
          >
            {t("waiting.look")}
          </button>
        </div>
      )}
      {isOpen ? (
        <SyncDialog
          onClose={() => {
            setIsOpen(false);
          }}
        />
      ) : null}
    </div>
  );
}

/** When this device was last in step with the server, and what waits. */
export function SyncDialog({
  onClose,
  recheckSession,
}: Readonly<{
  onClose: () => void;
  /** Asks the server about a session it has not confirmed yet. */
  recheckSession?: (() => Promise<unknown>) | undefined;
}>) {
  const { t, i18n } = useTranslation();
  const { layer, waiting, inStepAt = null } = useServerLayer();
  const isOffline = useIsOffline();
  const [attempt, setAttempt] = useState<"none" | "pending" | "over">("none");
  const tryNow = async () => {
    setAttempt("pending");
    try {
      await recheckSession?.();
      await layer?.tryNow();
    } catch {
      // What is shown says how it went.
    }
    setAttempt("over");
  };
  return (
    <Dialog title={t("waiting.title")} onClose={onClose}>
      <p className="m-0">
        {inStepAt === null
          ? t("waiting.neverInStep")
          : t("waiting.inStep", {
              date: new Intl.DateTimeFormat(i18n.language, {
                dateStyle: "medium",
                timeStyle: "short",
              }).format(new Date(inStepAt)),
            })}
      </p>
      <p className="t-small t-muted mt-1 mb-0">
        {waiting.length === 0
          ? t("waiting.nothing")
          : t("waiting.count", { count: waiting.length })}
      </p>
      <div className="mt-4 flex flex-wrap items-center gap-3">
        <button
          type="button"
          className="btn btn--secondary btn--sm"
          disabled={attempt === "pending" || layer === null}
          onClick={() => void tryNow()}
        >
          {t(attempt === "pending" ? "waiting.trying" : "waiting.tryNow")}
        </button>
        <span role="status" className="t-small">
          {attempt === "over" && isOffline ? t("waiting.noAnswer") : null}
        </span>
      </div>
      {layer === null || waiting.length === 0 ? null : (
        <ul className="item-list mt-4">
          {waiting.map((change) => (
            <li key={change.id} className="py-3">
              <Change layer={layer} change={change} />
            </li>
          ))}
        </ul>
      )}
    </Dialog>
  );
}

function Change({
  layer,
  change,
}: Readonly<{ layer: ServerLayer; change: WaitingChange }>) {
  const { t, i18n } = useTranslation();
  const [pending, setPending] = useState(false);
  const [failed, setFailed] = useState(false);
  const { place, placeThere } = change;
  const placeOf = (said: WaitingChange["place"]) => {
    if (said === null) return null;
    const { unit, value } = said;
    if (unit === "Words") return String(value);
    if (unit === "Books") return t("waiting.books", { count: Number(value) });
    return unit === "Stars"
      ? t("waiting.stars", {
          stars: new Intl.NumberFormat(i18n.language).format(Number(value)),
        })
      : t(`reading.units.value.${unit}`, { value });
  };
  const decide = (decision: () => Promise<boolean>) => {
    setPending(true);
    setFailed(false);
    void decision()
      .catch(() => false)
      .then((done) => {
        setPending(false);
        setFailed(!done);
      });
  };
  return (
    <>
      <p className="m-0 font-semibold">
        {t(`waiting.what.${change.operation}`, {
          defaultValue: t("waiting.what.other"),
        })}
      </p>
      <p className="t-small t-muted m-0">
        {[
          change.title,
          placeThere === null ? placeOf(place) : null,
          new Intl.DateTimeFormat(i18n.language, {
            dateStyle: "medium",
            timeStyle: "short",
          }).format(new Date(change.createdAt)),
        ]
          .filter((text) => text !== null)
          .join(" · ")}
      </p>
      {change.state === "held" ? (
        <p className="t-small mt-2 mb-0">{t("waiting.held")}</p>
      ) : null}
      {change.state === "conflict" ? (
        <>
          <p className="t-small mt-2 mb-0">
            {change.isRefused
              ? t("waiting.explainRefused")
              : placeThere === null
                ? t("waiting.explain")
                : t("waiting.places", {
                    mine: placeOf(place),
                    theirs: placeOf(placeThere),
                  })}
            {change.followers === 0
              ? null
              : ` ${t("waiting.followers", { count: change.followers })}`}
          </p>
          <div className="mt-3 flex flex-wrap gap-2">
            <button
              type="button"
              className="btn btn--primary btn--sm"
              disabled={pending}
              onClick={() => {
                decide(() => layer.keep(change.id));
              }}
            >
              {t(change.isRefused ? "waiting.again" : "waiting.keep")}
            </button>
            <button
              type="button"
              className="btn btn--secondary btn--sm"
              disabled={pending}
              onClick={() => {
                decide(() => layer.discard(change.id).then(() => true));
              }}
            >
              {t("waiting.discard")}
            </button>
          </div>
          {failed ? (
            <p role="alert" className="field__error mt-2">
              {t("waiting.failed")}
            </p>
          ) : null}
        </>
      ) : null}
    </>
  );
}
