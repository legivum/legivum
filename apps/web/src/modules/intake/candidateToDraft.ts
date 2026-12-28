import type { IntakeDraftV1 } from "../../offline";

import { canonicalFormat, compatibleMedium } from "./intakeDrafts";
import { createRandomId } from "../../shared/platform/randomId";

/** The details every kind of suggestion shares. */
export interface DraftCandidate {
  readonly isbn: string | null;
  readonly title: string;
  readonly subtitle: string | null;
  readonly titleLanguage: string | null;
  readonly editionLanguage: string | null;
  readonly publisher: string | null;
  readonly publicationPlace?: string | null;
  readonly publicationYear: number | string | null;
  readonly pageCount: number | string | null;
  readonly editionNumber?: number | string | null;
  readonly editionStatement?: string | null;
  readonly seriesTitle?: string | null;
  readonly seriesNumber?: string | null;
  readonly heightMillimetres?: number | string | null;
  readonly authors: readonly string[];
  readonly translators: readonly string[];
  readonly format: string;
  readonly sharedEditionId: string | null;
}

export interface IntakeSessionDefaults {
  readonly copyMedium: "Physical" | "Digital";
  readonly hideFromPublic: boolean;
  readonly locationId: string | null;
}

export const defaultIntakeSessionDefaults: IntakeSessionDefaults = {
  copyMedium: "Physical",
  hideFromPublic: false,
  locationId: null,
};

// A physical location can only describe a physical copy, so a digital draft
// always drops the session's default location.
export function locationForMedium(
  medium: "Physical" | "Digital",
  locationId: string | null,
): string | null {
  return medium === "Physical" ? locationId : null;
}

export function candidateToDraft(
  candidate: DraftCandidate,
  libraryId: string,
  defaults: IntakeSessionDefaults,
): IntakeDraftV1 {
  const now = Date.now();
  const format = canonicalFormat(candidate.format);
  const copyMedium = compatibleMedium(format, defaults.copyMedium);
  const metadata = {
    title: candidate.title,
    subtitle: candidate.subtitle,
    titleLanguage: candidate.titleLanguage,
    editionLanguage: candidate.editionLanguage,
    publisher: candidate.publisher,
    ...(candidate.publicationPlace === undefined
      ? {}
      : { publicationPlace: candidate.publicationPlace }),
    publicationYear: numberValue(candidate.publicationYear),
    pageCount: numberValue(candidate.pageCount),
    ...(candidate.editionNumber === undefined
      ? {}
      : { editionNumber: numberValue(candidate.editionNumber) }),
    ...(candidate.editionStatement === undefined
      ? {}
      : { editionStatement: candidate.editionStatement }),
    ...(candidate.seriesTitle == null
      ? {}
      : {
          seriesTitle: candidate.seriesTitle,
          seriesNumber: candidate.seriesNumber ?? null,
        }),
    ...(candidate.heightMillimetres == null
      ? {}
      : { heightMillimetres: numberValue(candidate.heightMillimetres) }),
    authors: candidate.authors,
    translators: candidate.translators,
    isbn: candidate.isbn,
    format,
    copyMedium,
    hideFromPublic: defaults.hideFromPublic,
    locationId: locationForMedium(copyMedium, defaults.locationId),
  } as const;
  const common = {
    id: createRandomId(),
    version: 1 as const,
    libraryId,
    idempotencyKey: createRandomId(),
    status: "Ready" as const,
    failureKind: null,
    createdAt: now,
    updatedAt: now,
  };
  return candidate.sharedEditionId === null
    ? { ...common, source: "Manual", book: metadata }
    : {
        ...common,
        source: "SharedCatalog",
        book: { ...metadata, sharedEditionId: candidate.sharedEditionId },
      };
}

/** A draft that says nothing yet but where the copy goes. */
export function blankDraft(
  libraryId: string,
  defaults: IntakeSessionDefaults,
): IntakeDraftV1 {
  return candidateToDraft(
    {
      isbn: null,
      title: "",
      subtitle: null,
      titleLanguage: null,
      editionLanguage: null,
      publisher: null,
      publicationYear: null,
      pageCount: null,
      authors: [],
      translators: [],
      format: "Print",
      sharedEditionId: null,
    },
    libraryId,
    defaults,
  );
}

function numberValue(value: number | string | null): number | null {
  if (value === null) return null;
  const parsed = typeof value === "number" ? value : Number(value);
  return Number.isSafeInteger(parsed) && parsed > 0 ? parsed : null;
}
