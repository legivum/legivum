import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";

import type { ServerLayer, WaitingChange } from "../../local/layer/serverLayer";
import { useServerLayer } from "../../local/layer/serverLayerContext";
import { Dialog } from "../../shared/ui/Dialog";

/** A change that is on its way needs no words before this. */
const UNREMARKABLE = 5_000;

/** Says what the server does not have yet, and asks where it did not agree. */
export function WaitingChanges({
  offline = false,
}: Readonly<{
  /** The app was opened without the server: one notice says both. */
  offline?: boolean;
}>) {
  const { t } = useTranslation();
  const { layer, waiting } = useServerLayer();
  const [now, setNow] = useState(() => Date.now());
  const [isOpen, setIsOpen] = useState(false);
  const isWaiting = waiting.length > 0;
  useEffect(() => {
    if (!isWaiting) return;
    const look = () => {
      setNow(Date.now());
    };
    queueMicrotask(look);
    const timer = window.setInterval(look, 2_000);
    return () => {
      window.clearInterval(timer);
    };
  }, [isWaiting]);

  const refused = waiting.filter(({ state }) => state === "conflict").length;
  const isLate = waiting.some(
    ({ createdAt }) => now - Date.parse(createdAt) > UNREMARKABLE,
  );
  const canLook = layer !== null && (refused > 0 || isLate);
  if (!canLook && !offline) return null;
  const count = waiting.length;
  const words = !canLook
    ? t("auth.session.offline")
    : refused > 0
      ? t("waiting.refused", { count: refused })
      : offline
        ? t("waiting.offline", { count })
        : t("waiting.later", { count });
  return (
    <div className="mx-auto mt-4 w-[min(100%,var(--page-max))] pr-[var(--edge-right)] pl-[var(--edge-left)]">
      <div
        className={refused > 0 || offline ? "notice notice--warn" : "notice"}
        role="status"
      >
        <span>{words}</span>
        {canLook ? (
          <button
            type="button"
            className="btn btn--secondary btn--sm"
            onClick={() => {
              setIsOpen(true);
            }}
          >
            {t("waiting.look")}
          </button>
        ) : null}
      </div>
      {isOpen && layer !== null ? (
        <Dialog
          title={t("waiting.title")}
          onClose={() => {
            setIsOpen(false);
          }}
        >
          <ul className="item-list border-t-0">
            {waiting.map((change) => (
              <li key={change.id} className="py-3">
                <Change layer={layer} change={change} />
              </li>
            ))}
          </ul>
        </Dialog>
      ) : null}
    </div>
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
            {placeThere === null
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
              {t("waiting.keep")}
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
