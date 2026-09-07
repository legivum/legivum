// Guided photo roles for on-device book OCR. A role is only a local routing
// signal that tells the extractor which fields a photo is a more reliable
// source for; it never leaves the device and never produces a definite field on
// its own. Pages without a role preserve the earlier (M3-OCR-001/002)
// role-neutral behaviour.
export type PhotoRole =
  "front-cover" | "title-page" | "imprint" | "back-cover" | "other";

export const PHOTO_ROLES: readonly PhotoRole[] = [
  "front-cover",
  "title-page",
  "imprint",
  "back-cover",
  "other",
];

// Sensible defaults following a natural capture order (cover, title, copyright,
// back). The user can change any role afterwards. Extra photos beyond the
// enumerated positions default to the low-confidence "other" role.
const DEFAULT_ROLE_ORDER: readonly PhotoRole[] = [
  "front-cover",
  "title-page",
  "imprint",
  "back-cover",
];

export function defaultPhotoRoleForIndex(index: number): PhotoRole {
  return DEFAULT_ROLE_ORDER[index] ?? "other";
}
