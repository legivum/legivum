import { useState } from "react";

import type { IntakeDraftV1 } from "../../../offline";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { blankDraft, type IntakeSessionDefaults } from "../candidateToDraft";
import { addFoundBook, noPhotos } from "../find/addFoundBook";
import { fieldsOf, type IntakeReviewFields } from "../intakeDrafts";
import type { LibraryLocationsState } from "../locations/useLibraryLocations";
import { AddResultNotice, type AddResult } from "./AddResultNotice";
import { BookDetailsForm } from "./BookDetailsForm";

export function ManualDraftForm({
  client,
  disabled,
  canAdd,
  defaults,
  libraryId,
  locations,
  onSave,
}: Readonly<{
  client: LegivumApiClient;
  disabled: boolean;
  canAdd: boolean;
  defaults: IntakeSessionDefaults;
  libraryId: string;
  locations: LibraryLocationsState;
  onSave: (draft: IntakeDraftV1) => Promise<boolean>;
}>) {
  const [typed, setTyped] = useState<Partial<IntakeReviewFields>>({});
  const [pending, setPending] = useState(false);
  const [result, setResult] = useState<AddResult | null>(null);
  const base = blankDraft(libraryId, defaults);

  const finish = async (draft: IntakeDraftV1, addNow: boolean) => {
    const { title } = draft.book;
    setPending(true);
    setResult(null);
    const outcome = addNow
      ? await addFoundBook(client, draft, noPhotos)
      : ({ kind: "failed", draft } as const);
    const kind =
      outcome.kind === "added"
        ? "added"
        : (await onSave(outcome.draft))
          ? "queued"
          : "failed";
    if (kind !== "failed") setTyped({});
    setResult({ title, kind });
    setPending(false);
  };

  return (
    <section className="panel stack">
      <BookDetailsForm
        client={client}
        base={base}
        fields={{ ...fieldsOf(base), ...typed }}
        idPrefix="intake-manual"
        locations={locations}
        preferredMedium={defaults.copyMedium}
        disabled={disabled}
        canAdd={canAdd}
        pending={pending}
        onChange={(change) => {
          setTyped((current) => ({ ...current, ...change }));
          setResult(null);
        }}
        onAdd={(draft) => void finish(draft, true)}
        onQueue={(draft) => void finish(draft, false)}
      />
      <div aria-live="polite">
        {result === null ? null : <AddResultNotice result={result} />}
      </div>
    </section>
  );
}
