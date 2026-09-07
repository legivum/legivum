import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { userEvent } from "vitest/browser";
import { I18nextProvider } from "react-i18next";

import { createAppI18n } from "../../shared/i18n/i18n";
import type { IntakeDraftV1 } from "../../offline";
import { PhotoOcrDraftForm } from "./components/PhotoOcrDraftForm";
import type { PhotoOcrEngine } from "./ocr/photoOcrEngine";

const libraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de7";

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
});

describe("photo OCR intake", () => {
  it("processes multiple photos locally and queues editable extracted metadata", async () => {
    const recognize = vi.fn<PhotoOcrEngine>((photos, signal, onProgress) => {
      expect(signal.aborted).toBe(false);
      expect(photos.map((photo) => photo.name)).toEqual([
        "cover.jpg",
        "copyright.jpg",
      ]);
      onProgress({
        photoIndex: 1,
        photoCount: 2,
        recognitionProgress: 0.75,
        status: "recognizing text",
      });
      return Promise.resolve([
        {
          text: "Başlık: Tanrısal Öngörü Üzerine\nYazar: Seneca",
          confidence: 95,
        },
        {
          text: "Çeviren: C. Cengiz Çevik\n1. Basım 2025\n144 sayfa\nISBN 9786253841423",
          confidence: 91,
        },
      ]);
    });
    const savedDrafts: IntakeDraftV1[] = [];
    const onSave = vi.fn((draft: IntakeDraftV1) => {
      savedDrafts.push(draft);
      return Promise.resolve(true);
    });
    const fetchSpy = vi.spyOn(window, "fetch");

    await renderForm(recognize, onSave);
    const files = [image("cover.jpg"), image("copyright.jpg")];
    fireEvent.change(screen.getByLabelText("Choose photos"), {
      target: { files },
    });
    expect(await screen.findByAltText("Selected book photo 1")).toBeVisible();
    expect(screen.getByText("2 of 4 photos selected")).toBeVisible();

    await userEvent.click(screen.getByRole("button", { name: "Read photos" }));
    expect(
      await screen.findByDisplayValue("Tanrısal Öngörü Üzerine"),
    ).toBeVisible();
    expect(screen.getByDisplayValue("C. Cengiz Çevik")).toBeVisible();
    expect(screen.getByDisplayValue("9786253841423")).toBeVisible();
    // The photographed "1. Basım 2025" auto-fills the edition fields
    // conservatively while keeping 2025 as the publication year, never as the
    // edition number.
    expect(
      screen.getByLabelText("Edition number (optional)"),
    ).toHaveDisplayValue("1");
    expect(
      screen.getByLabelText("Edition statement (optional)"),
    ).toHaveDisplayValue("1. Basım");
    await userEvent.fill(screen.getByLabelText("Title"), "Tanrısal Öngörü");
    // The user reviews and overrides the auto-filled edition suggestions.
    await userEvent.fill(
      screen.getByLabelText("Edition number (optional)"),
      "3",
    );
    await userEvent.fill(
      screen.getByLabelText("Edition statement (optional)"),
      "Revised third edition",
    );
    await userEvent.click(
      screen.getByRole("button", { name: "Add photo draft to review" }),
    );

    await waitFor(() => {
      expect(onSave).toHaveBeenCalledOnce();
    });
    expect(savedDrafts[0]).toMatchObject({
      source: "Manual",
      book: {
        title: "Tanrısal Öngörü",
        authors: ["Seneca"],
        translators: ["C. Cengiz Çevik"],
        isbn: "9786253841423",
        editionNumber: 3,
        editionStatement: "Revised third edition",
        pageCount: 144,
      },
    });
    expect(fetchSpy).not.toHaveBeenCalled();
  });

  it("rejects a fifth photo before running OCR", async () => {
    const recognize = vi.fn<PhotoOcrEngine>();
    await renderForm(
      recognize,
      vi.fn(() => Promise.resolve(true)),
    );
    fireEvent.change(screen.getByLabelText("Choose photos"), {
      target: {
        files: [
          image("1.jpg"),
          image("2.jpg"),
          image("3.jpg"),
          image("4.jpg"),
          image("5.jpg"),
        ],
      },
    });
    expect(
      await screen.findByText("Choose no more than four photos for one book."),
    ).toBeVisible();
    expect(recognize).not.toHaveBeenCalled();
  });

  it("cancels active recognition without losing selected photos", async () => {
    const recognize: PhotoOcrEngine = (_photos, signal) =>
      new Promise((_, reject) => {
        signal.addEventListener(
          "abort",
          () => {
            reject(new DOMException("cancelled", "AbortError"));
          },
          { once: true },
        );
      });
    await renderForm(
      recognize,
      vi.fn(() => Promise.resolve(true)),
    );
    fireEvent.change(screen.getByLabelText("Choose photos"), {
      target: { files: [image("cover.jpg")] },
    });
    await userEvent.click(screen.getByRole("button", { name: "Read photos" }));
    await userEvent.click(
      await screen.findByRole("button", { name: "Cancel" }),
    );
    expect(
      await screen.findByRole("button", { name: "Read photos" }),
    ).toBeEnabled();
    expect(screen.getByAltText("Selected book photo 1")).toBeVisible();
  });
});

async function renderForm(
  recognize: PhotoOcrEngine,
  onSave: Parameters<typeof PhotoOcrDraftForm>[0]["onSave"],
) {
  const i18n = await createAppI18n({ storage: { getItem: () => "en" } });
  return render(
    <I18nextProvider i18n={i18n}>
      <PhotoOcrDraftForm
        defaults={{ copyMedium: "Physical", hideFromPublic: false }}
        disabled={false}
        libraryId={libraryId}
        onSave={onSave}
        recognize={recognize}
      />
    </I18nextProvider>,
  );
}

function image(name: string) {
  return new File([new Uint8Array([1, 2, 3])], name, { type: "image/jpeg" });
}
