import { describe, expect, it } from "vitest";

import {
  PHOTO_ROLES,
  defaultPhotoRoleForIndex,
  type PhotoRole,
} from "./photoRoles";

describe("guided photo roles", () => {
  it("enumerates the five supported roles", () => {
    expect(PHOTO_ROLES).toEqual([
      "front-cover",
      "title-page",
      "imprint",
      "back-cover",
      "other",
    ]);
  });

  it("defaults photos to a natural capture order and falls back to other", () => {
    const defaults: PhotoRole[] = [0, 1, 2, 3, 4].map(defaultPhotoRoleForIndex);
    expect(defaults).toEqual([
      "front-cover",
      "title-page",
      "imprint",
      "back-cover",
      "other",
    ]);
  });
});
