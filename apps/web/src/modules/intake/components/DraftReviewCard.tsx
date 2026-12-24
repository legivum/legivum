import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";

import type { IntakeDraftV1 } from "../../../offline";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import type { BookSide } from "../../media";
import { submitIntakeDraft } from "../batchIntake";
import type { BookPhotos } from "../find/addFoundBook";
import { CoverCamera } from "../find/CoverCamera";
import { PhotoPart } from "../find/PhotoPart";
import {
  createReviewedDraft,
  fieldsOf,
  isDraftMetadataEdited,
  isDraftReviewEdited,
  type IntakeReviewFields,
} from "../intakeDrafts";
import type { LibraryLocationsState } from "../locations/useLibraryLocations";
import { BookFields } from "./BookFields";

export function DraftReviewCard({
  client,
  disabled = false,
  draft,
  locations,
  photos,
  photosFailed = false,
  onAdded,
  onPhotos,
  onRemove,
  onSave,
  onDirtyChange,
}: Readonly<{
  client: LegivumApiClient;
  disabled?: boolean;
  draft: IntakeDraftV1;
  locations: LibraryLocationsState;
  photos: BookPhotos;
  /** The book was added, but its photos were not stored. */
  photosFailed?: boolean;
  onAdded: (draft: IntakeDraftV1, catalogEntryId: string) => Promise<void>;
  onPhotos: (draft: IntakeDraftV1, photos: BookPhotos) => void;
  onRemove: (draft: IntakeDraftV1) => Promise<void>;
  onSave: (draft: IntakeDraftV1) => Promise<boolean>;
  onDirtyChange: (draftId: string, dirty: boolean) => void;
}>) {
  const { t } = useTranslation();
  const [fields, setFields] = useState<IntakeReviewFields>(() =>
    fieldsOf(draft),
  );
  const [pending, setPending] = useState(false);
  const [camera, setCamera] = useState<BookSide | null>(null);
  const [validationError, setValidationError] = useState(false);
  const [submitError, setSubmitError] = useState(false);
  const dirty = isDraftReviewEdited(draft, fields);

  useEffect(() => {
    onDirtyChange(draft.id, dirty);
    return () => {
      onDirtyChange(draft.id, false);
    };
  }, [dirty, draft.id, onDirtyChange]);

  const update = (change: Partial<IntakeReviewFields>) => {
    setFields((current) => ({ ...current, ...change }));
    setValidationError(false);
    setSubmitError(false);
  };

  const reviewed = () => createReviewedDraft(draft, fields);
  const save = async () => {
    const next = reviewed();
    if (next === null) {
      setValidationError(true);
      return null;
    }
    return (await onSave(next)) ? next : null;
  };
  const submit = async () => {
    const next = await save();
    if (next === null) return;
    setPending(true);
    const submitted = await submitIntakeDraft(client, next);
    if (submitted.catalogEntryId !== null)
      await onAdded(submitted.draft, submitted.catalogEntryId);
    await onSave(submitted.draft);
    setSubmitError(submitted.catalogEntryId === null);
    setPending(false);
  };

  return (
    <article aria-label={draft.book.title} className="panel">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <span className="marker marker--brand self-start">
          {t(
            draft.source === "Manual"
              ? "intake.queue.manual"
              : "intake.queue.shared",
          )}
        </span>
        <span className="marker">
          {t(
            draft.status === "Added"
              ? "intake.queue.added"
              : "intake.queue.ready",
          )}
        </span>
      </div>
      {draft.status === "Added" ? null : (
        <div className="mt-4 flex flex-wrap gap-4">
          {(["front", "spine"] as const).map((side) => (
            <PhotoPart
              key={side}
              side={side}
              photo={photos[side]}
              disabled={disabled || pending}
              onOpen={() => {
                setCamera(side);
              }}
              onClear={() => {
                onPhotos(draft, { ...photos, [side]: null });
              }}
            />
          ))}
          {photos.front === null && photos.spine === null ? null : (
            <p className="field__hint m-0 basis-full">
              {t("intake.queue.photosWait")}
            </p>
          )}
        </div>
      )}
      {photosFailed ? (
        <p role="status" className="notice notice--warn mt-3">
          <span>{t("intake.queue.photosFailed")}</span>
        </p>
      ) : null}
      {camera === null ? null : (
        <CoverCamera
          side={camera}
          onCapture={(photo) => {
            onPhotos(draft, { ...photos, [camera]: photo });
            setCamera(null);
          }}
          onClose={() => {
            setCamera(null);
          }}
        />
      )}
      <BookFields
        client={client}
        idPrefix={`draft-${draft.id}`}
        fields={fields}
        disabled={disabled || draft.status === "Added"}
        locations={locations}
        locationWillClear={draft.book.locationId !== null}
        onChange={update}
      />
      {draft.source === "SharedCatalog" &&
      isDraftMetadataEdited(draft, fields) ? (
        <p className="mt-2 text-xs leading-5 text-muted">
          {t("intake.queue.editedShared")}
        </p>
      ) : null}
      {validationError ? (
        <p role="alert" className="mt-3 text-sm font-semibold text-ink">
          {t("intake.manual.validation")}
        </p>
      ) : null}
      {submitError ? (
        <p role="status" className="mt-3 text-sm font-semibold text-ink">
          {t("intake.queue.submitError")}
        </p>
      ) : null}
      <div className="mt-5 flex flex-wrap gap-3">
        {draft.status === "Ready" ? (
          <>
            <button
              type="button"
              disabled={disabled || pending}
              onClick={() => {
                void save();
              }}
              className="btn btn--secondary"
            >
              {t("intake.queue.save")}
            </button>
            <button
              type="button"
              disabled={disabled || pending}
              onClick={() => {
                void submit();
              }}
              className="btn btn--primary"
            >
              {pending ? t("intake.queue.adding") : t("intake.queue.add")}
            </button>
          </>
        ) : null}
        <button
          type="button"
          disabled={disabled || pending}
          onClick={() => {
            void onRemove(draft);
          }}
          className="btn btn--ghost btn--sm"
        >
          {t("intake.queue.remove")}
        </button>
      </div>
    </article>
  );
}
