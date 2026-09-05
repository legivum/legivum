import type { IntakeDraftV1 } from "../../offline";

import type { IsbnIntakeCandidate } from "./isbnLookupApi";
import { canonicalFormat, compatibleMedium } from "./intakeDrafts";

export interface IntakeSessionDefaults {
  readonly copyMedium: "Physical" | "Digital";
  readonly hideFromPublic: boolean;
}

export const defaultIntakeSessionDefaults: IntakeSessionDefaults = {
  copyMedium: "Physical",
  hideFromPublic: false,
};

export function candidateToDraft(
  candidate: IsbnIntakeCandidate,
  libraryId: string,
  defaults: IntakeSessionDefaults,
): IntakeDraftV1 {
  const now = Date.now();
  const format = canonicalFormat(candidate.format);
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
    copyMedium: compatibleMedium(format, defaults.copyMedium),
    hideFromPublic: defaults.hideFromPublic,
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
