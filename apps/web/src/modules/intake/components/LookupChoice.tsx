import { useTranslation } from "react-i18next";

import {
  storeLookupChoice,
  type LookupChoice as Choice,
} from "../../../local/internet/lookupChoice";

/**
 * For a phone without a server: asks once, before anything is looked up, and
 * says what leaves the phone. Afterwards it is the switch.
 */
export function LookupChoice({ choice }: Readonly<{ choice: Choice }>) {
  const { t } = useTranslation();
  const explained = (
    <>
      <p className="field__hint m-0">{t("intake.lookup.sent")}</p>
      <p className="field__hint m-0">{t("intake.lookup.limits")}</p>
    </>
  );
  if (choice === "undecided")
    return (
      <section className="panel stack mb-4" aria-labelledby="lookup-title">
        <h2 id="lookup-title" className="t-h3">
          {t("intake.lookup.question")}
        </h2>
        {explained}
        <div className="flex flex-wrap gap-3">
          <button
            type="button"
            className="btn btn--primary"
            onClick={() => {
              storeLookupChoice("on");
            }}
          >
            {t("intake.lookup.yes")}
          </button>
          <button
            type="button"
            className="btn btn--secondary"
            onClick={() => {
              storeLookupChoice("off");
            }}
          >
            {t("intake.lookup.no")}
          </button>
        </div>
      </section>
    );
  return (
    <section className="panel stack mt-4">
      <label className="flex items-center gap-2">
        <input
          type="checkbox"
          className="size-4 accent-brand"
          checked={choice === "on"}
          onChange={(event) => {
            storeLookupChoice(event.target.checked ? "on" : "off");
          }}
        />
        {t("intake.lookup.switch")}
      </label>
      {explained}
    </section>
  );
}
