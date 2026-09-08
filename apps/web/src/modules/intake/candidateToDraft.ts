import type { IntakeDraftV1 } from "../../offline";

import type { IsbnIntakeCandidate } from "./isbnLookupApi";
import { canonicalFormat, compatibleMedium } from "./intakeDrafts";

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
  candidate: IsbnIntakeCandidate,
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
    publicationYear: numberValue(candidate.publicationYear),
    pageCount: numberValue(candidate.pageCount),
    authors: candidate.authors,
    translators: candidate.translators,
    isbn: candidate.isbn,
    format,
    copyMedium,
    hideFromPublic: defaults.hideFromPublic,
    locationId: locationForMedium(copyMedium, defaults.locationId),
  } as const;
  const common = {
    id: crypto.randomUUID(),
    version: 1 as const,
    libraryId,
    idempotencyKey: crypto.randomUUID(),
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

function numberValue(value: number | string | null): number | null {
  if (value === null) return null;
  const parsed = typeof value === "number" ? value : Number(value);
  return Number.isSafeInteger(parsed) && parsed > 0 ? parsed : null;
}
