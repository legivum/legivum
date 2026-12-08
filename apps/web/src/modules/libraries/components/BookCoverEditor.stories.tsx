import { useMemo, useState } from "react";
import type { Meta, StoryContext, StoryObj } from "@storybook/react-vite";
import { expect, userEvent } from "storybook/test";
import { I18nextProvider } from "react-i18next";

import { createLegivumApiClient } from "../../../shared/api/apiClient";
import { createAppI18n } from "../../../shared/i18n/i18n";
import { BookCoverEditor } from "./BookCoverEditor";

type EditorState =
  "empty" | "present" | "loading" | "error" | "viewer" | "unavailable";
type StoryProps = Readonly<{ state: EditorState; language: "en" | "tr" }>;
const english = await createAppI18n({ storage: { getItem: () => "en" } });
const turkish = await createAppI18n({ storage: { getItem: () => "tr" } });

function EditorStory({ state, language }: StoryProps) {
  const [open, setOpen] = useState(false);
  const client = useMemo(
    () =>
      createLegivumApiClient({
        baseUrl: window.location.origin,
        fetch: (input) => {
          const request = new Request(input);
          if (state === "loading") {
            return new Promise<Response>((_resolve, reject) => {
              request.signal.addEventListener(
                "abort",
                () => {
                  reject(
                    new DOMException("Story request aborted.", "AbortError"),
                  );
                },
                { once: true },
              );
            });
          }
          if (state === "error" || request.method !== "GET") {
            return Promise.resolve(
              Response.json(
                {
                  status: 503,
                  code: "legivum.media.cover_unavailable",
                  traceId: "story",
                },
                { status: 503 },
              ),
            );
          }
          const present = state !== "empty";
          return Promise.resolve(
            Response.json({
              revision: present ? 1 : 0,
              present,
              canEdit: state !== "viewer",
              width: present ? 600 : null,
              height: present ? 900 : null,
              design: present ? "band:7" : null,
            }),
          );
        },
      }),
    [state],
  );
  return (
    <I18nextProvider i18n={language === "tr" ? turkish : english}>
      <main className="min-h-screen bg-canvas p-6 text-ink">
        <h1 className="font-display text-3xl">
          {language === "tr" ? "Kitap kapağı" : "Book cover"}
        </h1>
        <button
          className="button-secondary mt-6"
          type="button"
          onClick={() => {
            setOpen(true);
          }}
        >
          {language === "tr" ? "Kapağı yönet" : "Manage cover"}
        </button>
        {open ? (
          <BookCoverEditor
            client={client}
            libraryId="11111111-1111-7111-8111-111111111111"
            catalogEntryId="22222222-2222-7222-8222-222222222222"
            book={{ title: "İnce Memed", author: "Yaşar Kemal" }}
            onClose={() => {
              setOpen(false);
            }}
            onChanged={() => undefined}
          />
        ) : null}
      </main>
    </I18nextProvider>
  );
}

const meta = {
  title: "Libraries/Cover editor",
  component: EditorStory,
  args: { state: "empty", language: "en" },
  parameters: {
    layout: "fullscreen",
    viewport: {
      options: {
        legivumNarrow: {
          name: "Legivum narrow",
          styles: { width: "390px", height: "844px" },
        },
      },
    },
  },
} satisfies Meta<typeof EditorStory>;
export default meta;
type Story = StoryObj<typeof meta>;

export const NoCover: Story = {
  play: async ({ canvas }) => {
    await openEditor(canvas);
    // Without a photo the editor opens on the generated designs.
    await expect(
      await canvas.findByRole("button", { name: "Use this design" }),
    ).toBeEnabled();
    await expect(
      canvas.getByRole("button", { name: "Classic" }),
    ).toHaveAttribute("aria-pressed", "true");
    await userEvent.click(canvas.getByRole("button", { name: "Photo" }));
    await expect(
      canvas.getByText("This book has no private cover yet."),
    ).toBeVisible();
    await expect(
      canvas.queryByRole("button", { name: "Remove cover" }),
    ).toBeNull();
  },
};
export const ExistingCover: Story = {
  args: { state: "present" },
  play: async ({ canvas }) => {
    await openEditor(canvas);
    await expect(
      await canvas.findByRole("button", { name: "Remove cover" }),
    ).toBeEnabled();
    await userEvent.click(canvas.getByRole("button", { name: "Design" }));
    await expect(
      canvas.getByText(/The photo stays on the front/u),
    ).toBeVisible();
    await expect(canvas.getByRole("button", { name: "Band" })).toHaveAttribute(
      "aria-pressed",
      "true",
    );
  },
};
export const NarrowTurkish: Story = {
  args: { state: "present", language: "tr" },
  globals: { viewport: { value: "legivumNarrow", isRotated: false } },
  play: async ({ canvas }) => {
    await openEditor(canvas);
    await expect(await canvas.findByLabelText("Fotoğraf seç")).toBeVisible();
  },
};
export const NarrowTurkishDesigns: Story = {
  args: { state: "empty", language: "tr" },
  globals: { viewport: { value: "legivumNarrow", isRotated: false } },
  play: async ({ canvas }) => {
    await openEditor(canvas);
    await expect(
      await canvas.findByRole("group", { name: "Renk" }),
    ).toBeVisible();
    await userEvent.click(canvas.getByRole("button", { name: "Petrol" }));
    await expect(
      canvas.getByRole("button", { name: "Petrol" }),
    ).toHaveAttribute("aria-pressed", "true");
  },
};
export const Loading: Story = {
  args: { state: "loading" },
  play: async ({ canvas }) => {
    await openEditor(canvas);
    await expect(await canvas.findByRole("status")).toBeVisible();
    await expect(
      canvas.queryByRole("button", { name: "Use this design" }),
    ).toBeNull();
  },
};
export const MetadataError: Story = {
  args: { state: "error" },
  play: async ({ canvas }) => {
    await openEditor(canvas);
    await expect(await canvas.findByRole("alert")).toBeVisible();
  },
};
export const ReadOnly: Story = {
  args: { state: "viewer" },
  play: async ({ canvas }) => {
    await openEditor(canvas);
    await expect(
      await canvas.findByText(
        "You can view this cover. An editor can change it.",
      ),
    ).toBeVisible();
    await expect(canvas.queryByLabelText("Choose a photo")).toBeNull();
    await expect(
      canvas.queryByRole("button", { name: "Use this design" }),
    ).toBeNull();
  },
};
export const StorageUnavailable: Story = {
  args: { state: "unavailable" },
  play: async ({ canvas }) => {
    await openEditor(canvas);
    await userEvent.click(
      await canvas.findByRole("button", { name: "Remove cover" }),
    );
    await expect(
      await canvas.findByText("Cover storage is busy. Try again shortly."),
    ).toBeVisible();
    await expect(
      canvas.getByRole("button", { name: "Remove cover" }),
    ).toBeEnabled();
  },
};
export const KeyboardFocus: Story = {
  play: async ({ canvas }) => {
    await openEditor(canvas);
    const close = await canvas.findByRole("button", { name: "Close" });
    await expect(close).toHaveFocus();
    await canvas.findByRole("button", { name: "Use this design" });
    await userEvent.tab();
    await expect(canvas.getByRole("button", { name: "Design" })).toHaveFocus();
    await userEvent.tab({ shift: true });
    await expect(close).toHaveFocus();
    await userEvent.click(close);
    await expect(canvas.queryByRole("dialog")).toBeNull();
    await expect(
      canvas.getByRole("button", { name: "Manage cover" }),
    ).toHaveFocus();
  },
};

async function openEditor(canvas: StoryContext["canvas"]) {
  await userEvent.click(
    await canvas.findByRole("button", { name: /Manage cover|Kapağı yönet/u }),
  );
}
