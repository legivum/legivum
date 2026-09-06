export const MAX_OCR_PHOTOS = 4;
export const MAX_OCR_PHOTO_BYTES = 12 * 1024 * 1024;

const supportedImageTypes = new Set(["image/jpeg", "image/png", "image/webp"]);

export type PhotoSelectionFailure = "too-many" | "unsupported" | "too-large";

export type PhotoSelectionResult =
  | { readonly kind: "accepted"; readonly files: readonly File[] }
  | {
      readonly kind: "rejected";
      readonly failure: PhotoSelectionFailure;
      readonly fileName?: string;
    };

export function selectOcrPhotos(
  existingCount: number,
  candidates: readonly File[],
): PhotoSelectionResult {
  if (existingCount < 0 || existingCount + candidates.length > MAX_OCR_PHOTOS) {
    return { kind: "rejected", failure: "too-many" };
  }

  for (const file of candidates) {
    if (!supportedImageTypes.has(file.type)) {
      return { kind: "rejected", failure: "unsupported", fileName: file.name };
    }
    if (file.size === 0 || file.size > MAX_OCR_PHOTO_BYTES) {
      return { kind: "rejected", failure: "too-large", fileName: file.name };
    }
  }

  return { kind: "accepted", files: candidates };
}
