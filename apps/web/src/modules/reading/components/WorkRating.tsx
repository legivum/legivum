import { useRef, useState, type Ref } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { Icon } from "../../../shared/ui/Icon";
import {
  getReadingStates,
  removeWorkRating,
  setWorkRating,
  type Rating,
} from "../api/readingApi";
import { StarRating } from "./StarRating";

// The reader's own rating of a work, saved as soon as it is chosen.
export function WorkRating({
  sliderRef,
  client,
  workId,
  rating,
  finished,
}: Readonly<{
  sliderRef?: Ref<HTMLDivElement>;
  client: LegivumApiClient;
  workId: string;
  rating: Rating | null;
  /** Asks for a rating instead of only offering one. */
  finished: boolean;
}>) {
  const { t } = useTranslation();
  const ownSlider = useRef<HTMLDivElement | null>(null);
  // What this page saved; it counts until the page loads the rating again.
  const [local, setLocal] = useState<{
    readonly loaded: Rating | null;
    readonly saved: Rating | null;
  } | null>(null);
  const saved = local?.loaded === rating ? local.saved : rating;
  // Chosen but not answered yet; null asks to remove the rating.
  const [choice, setChoice] = useState<{ stars: number | null } | null>(null);
  const [message, setMessage] = useState<string | null>(null);
  const latest = useRef<{ stars: number | null } | null>(null);

  const stars =
    choice === null
      ? saved === null
        ? null
        : Number(saved.stars)
      : choice.stars;

  const choose = async (next: number | null) => {
    setChoice({ stars: next });
    setMessage(null);
    // The request that is on its way picks up the newest choice when it ends,
    // so quick changes neither race nor conflict with each other.
    const busy = latest.current !== null;
    latest.current = { stars: next };
    if (busy) return;

    let known = saved;
    let failure: string | null = null;
    for (;;) {
      const wanted: { stars: number | null } = latest.current;
      if (wanted.stars !== (known === null ? null : Number(known.stars))) {
        const outcome =
          wanted.stars !== null
            ? await setWorkRating(client, workId, wanted.stars, known)
            : known === null
              ? { kind: "ok" as const, rating: null }
              : await removeWorkRating(client, workId, known);
        if (outcome.kind === "ok") {
          known = outcome.rating;
        } else {
          if (outcome.kind === "conflict") {
            const states = await getReadingStates(client, [workId]);
            if (states.kind === "ok") known = states.items[0]?.rating ?? null;
          }
          failure =
            outcome.kind === "unauthorized"
              ? null
              : outcome.kind === "conflict"
                ? t("reading.rating.conflict")
                : outcome.kind === "not-found"
                  ? t("reading.rating.notFound")
                  : t("reading.rating.error");
          break;
        }
      }
      if (latest.current === wanted) break;
    }
    latest.current = null;
    setLocal({ loaded: rating, saved: known });
    setChoice(null);
    setMessage(failure);
  };

  return (
    <div className="work-rating">
      <p className="work-rating__label" aria-live="polite">
        {finished && stars === null
          ? t("reading.rating.prompt")
          : t("reading.rating.label")}
      </p>
      <div className="work-rating__row">
        <StarRating
          ref={(element) => {
            ownSlider.current = element;
            if (typeof sliderRef === "function") sliderRef(element);
            else if (sliderRef != null) sliderRef.current = element;
          }}
          label={t("reading.rating.label")}
          value={stars}
          onChange={(next) => void choose(next)}
        />
        {stars === null ? null : (
          <button
            type="button"
            className="btn btn--ghost btn--sm btn--icon"
            aria-label={t("reading.rating.remove")}
            title={t("reading.rating.remove")}
            onClick={() => {
              // This button goes away with the rating.
              ownSlider.current?.focus();
              void choose(null);
            }}
          >
            <Icon name="close" size={16} />
          </button>
        )}
      </div>
      {message === null ? null : (
        <p role="status" className="status-text">
          {message}
        </p>
      )}
    </div>
  );
}
