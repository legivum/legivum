import { describe, expect, it } from "vitest";

import { MAX_OCR_PHOTO_BYTES, selectOcrPhotos } from "./photoSelection";

describe("OCR photo selection", () => {
  it("accepts supported non-empty images within the four-photo boundary", () => {
    const photos = [image("cover.jpg"), image("copyright.png", "image/png")];
    expect(selectOcrPhotos(2, photos)).toEqual({
      kind: "accepted",
      files: photos,
    });
  });

  it("rejects too many, unsupported, empty, and oversized files", () => {
    expect(selectOcrPhotos(4, [image("extra.jpg")])).toMatchObject({
      kind: "rejected",
      failure: "too-many",
    });
    expect(selectOcrPhotos(0, [image("book.gif", "image/gif")])).toMatchObject({
      kind: "rejected",
      failure: "unsupported",
      fileName: "book.gif",
    });
    expect(
      selectOcrPhotos(0, [new File([], "empty.jpg", { type: "image/jpeg" })]),
    ).toMatchObject({
      kind: "rejected",
      failure: "too-large",
    });
    expect(
      selectOcrPhotos(0, [
        new File([new Uint8Array(MAX_OCR_PHOTO_BYTES + 1)], "huge.jpg", {
          type: "image/jpeg",
        }),
      ]),
    ).toMatchObject({ kind: "rejected", failure: "too-large" });
  });
});

function image(name: string, type = "image/jpeg") {
  return new File([new Uint8Array([1])], name, { type });
}
