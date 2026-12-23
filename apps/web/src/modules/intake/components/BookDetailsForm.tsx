import { useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import type { IntakeDraftV1 } from "../../../offline";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { createReviewedDraft, type IntakeReviewFields } from "../intakeDrafts";
import type { LibraryLocationsState } from "../locations/useLibraryLocations";
import { BookFields } from "./BookFields";

/**
 * Describes a whole book while it is in hand. What is known already is filled
 * in; the reader's own words stay when more becomes known.
 */
export function BookDetailsForm({
  client,
  base,
  fields,
  idPrefix,
  locations,
  preferredMedium,
  disabled,
  canAdd,
  pending,
  focusTitle = false,
  onChange,
  onAdd,
  onQueue,
}: Readonly<{
  client: LegivumApiClient;
  /** What the fields describe when nothing is typed. */
  base: IntakeDraftV1;
  fields: IntakeReviewFields;
  idPrefix: string;
  locations: LibraryLocationsState;
  preferredMedium: IntakeReviewFields["copyMedium"];
  disabled: boolean;
  /** Without the server a book can only wait in the queue. */
  canAdd: boolean;
  pending: boolean;
  focusTitle?: boolean;
  onChange: (change: Partial<IntakeReviewFields>) => void;
  onAdd: (draft: IntakeDraftV1) => void;
  onQueue: (draft: IntakeDraftV1) => void;
}>) {
  const { t } = useTranslation();
  const [invalid, setInvalid] = useState(false);
  const title = useRef<HTMLInputElement>(null);

  useEffect(() => {
    if (!focusTitle) return;
    title.current?.scrollIntoView({ behavior: "smooth", block: "center" });
    title.current?.focus({ preventScroll: true });
  }, [focusTitle]);

  const finish = (next: (draft: IntakeDraftV1) => void) => {
    const draft = createReviewedDraft(base, fields);
    setInvalid(draft === null);
    if (draft !== null) next(draft);
  };

  return (
    <form
      noValidate
      aria-labelledby={`${idPrefix}-heading`}
      onSubmit={(event) => {
        event.preventDefault();
        if (canAdd) finish(onAdd);
        else finish(onQueue);
      }}
    >
      <h2 id={`${idPrefix}-heading`} className="t-h3 mb-1">
        {t("intake.manual.title")}
      </h2>
      <p className="field__hint m-0">{t("intake.manual.description")}</p>
      <BookFields
        client={client}
        idPrefix={idPrefix}
        fields={fields}
        disabled={disabled || pending}
        locations={locations}
        preferredMedium={preferredMedium}
        titleRef={title}
        onChange={(change) => {
          setInvalid(false);
          onChange(change);
        }}
      />
      {invalid ? (
        <p role="alert" className="notice notice--error mt-3">
          <span>{t("intake.manual.validation")}</span>
        </p>
      ) : null}
      <div className="mt-5 flex flex-wrap gap-3">
        <button
          type="submit"
          disabled={disabled || pending || !canAdd}
          className="btn btn--primary"
        >
          {t(pending ? "intake.queue.adding" : "intake.queue.add")}
        </button>
        <button
          type="button"
          disabled={disabled || pending}
          onClick={() => {
            finish(onQueue);
          }}
          className="btn btn--secondary"
        >
          {t("intake.manual.queue")}
        </button>
      </div>
    </form>
  );
}
