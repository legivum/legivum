import { useMemo, type CSSProperties } from "react";
import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, userEvent } from "storybook/test";
import { I18nextProvider } from "react-i18next";
import { MemoryRouter } from "react-router";

import { createLegivumApiClient } from "../../../shared/api/apiClient";
import { createAppI18n } from "../../../shared/i18n/i18n";
import { AuthenticatedLibraryBooks } from "./LibraryBooksRoute";

type StoryState =
  "empty" | "populated" | "error" | "forbidden" | "create-error";
type StoryLanguage = "en" | "tr";
type StoryTheme = "light" | "dark";
type StoryProps = Readonly<{
  state: StoryState;
  language: StoryLanguage;
  theme: StoryTheme;
}>;

const libraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de7";
const englishI18n = await createAppI18n({ storage: { getItem: () => "en" } });
const turkishI18n = await createAppI18n({ storage: { getItem: () => "tr" } });
const book = {
  id: "01989d56-e1db-7d8f-8f38-4f4b5ec04df1",
  catalogEntryId: "01989d56-e1db-7d8f-8f38-4f4b5ec04df2",
  title: "A History of Philosophy",
  subtitle: "Greece and Rome",
  isbn: "9780385468435",
  format: "Print",
  medium: "Physical",
  authors: ["Frederick Copleston"],
  translators: [],
  createdAt: "2026-08-13T13:30:00Z",
};
const storyBooks = [
  book,
  {
    ...book,
    id: "01989d56-e1db-7d8f-8f38-4f4b5ec04df3",
    catalogEntryId: "01989d56-e1db-7d8f-8f38-4f4b5ec04df4",
    title: "Meditations",
    subtitle: null,
    isbn: null,
    format: "EBook",
    medium: "Digital",
    authors: ["Marcus Aurelius"],
  },
  {
    ...book,
    id: "01989d56-e1db-7d8f-8f38-4f4b5ec04df5",
    catalogEntryId: "01989d56-e1db-7d8f-8f38-4f4b5ec04df6",
    title: "The Odyssey",
    subtitle: "A new translation",
    isbn: null,
    format: "Audiobook",
    medium: "Digital",
    authors: ["Homer"],
    translators: ["Emily Wilson"],
  },
];
const darkTheme = {
  "--canvas": "#111815",
  "--paper": "#1b2521",
  "--paper-warm": "#302c25",
  "--ink": "#f3f0e9",
  "--muted": "#aeb9b4",
  "--line": "#38423e",
  "--brand": "#85c8b3",
  "--brand-contrast": "#10201a",
  "--brand-soft": "#20483c",
  "--accent": "#e1a86f",
  "--accent-soft": "#573b27",
  colorScheme: "dark",
} as CSSProperties;

function createStoryFetch(state: StoryState): typeof globalThis.fetch {
  return (input, init) => {
    const request = new Request(input, init);
    if (state === "error" || state === "forbidden") {
      return Promise.resolve(
        Response.json(
          {
            status: state === "forbidden" ? 403 : 503,
            code: "legivum.unavailable",
            traceId: "story",
          },
          { status: state === "forbidden" ? 403 : 503 },
        ),
      );
    }
    if (request.method === "GET") {
      return Promise.resolve(
        Response.json({
          items: state === "populated" ? storyBooks : [],
          nextCursor: null,
        }),
      );
    }
    if (state === "create-error") {
      return Promise.resolve(
        Response.json(
          { status: 503, code: "legivum.unavailable", traceId: "story" },
          { status: 503 },
        ),
      );
    }
    return Promise.resolve(
      Response.json(
        {
          id: book.id,
          libraryId,
          catalogEntryId: book.catalogEntryId,
          format: "Print",
          medium: "Physical",
          state: "Active",
          createdAt: book.createdAt,
        },
        { status: 201 },
      ),
    );
  };
}

function BooksStory({ state, language, theme }: StoryProps) {
  const client = useMemo(
    () =>
      createLegivumApiClient({
        baseUrl: window.location.origin,
        fetch: createStoryFetch(state),
      }),
    [state],
  );
  return (
    <I18nextProvider i18n={language === "tr" ? turkishI18n : englishI18n}>
      <div
        className="min-h-screen bg-canvas text-ink"
        style={theme === "dark" ? darkTheme : undefined}
      >
        <MemoryRouter>
          <AuthenticatedLibraryBooks client={client} libraryId={libraryId} />
        </MemoryRouter>
      </div>
    </I18nextProvider>
  );
}

const meta = {
  title: "Libraries/Book collection states",
  component: BooksStory,
  args: { state: "empty", language: "en", theme: "light" },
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
} satisfies Meta<typeof BooksStory>;

export default meta;
type Story = StoryObj<typeof meta>;

export const Empty: Story = {
  play: async ({ canvas }) => {
    await expect(
      await canvas.findByRole("heading", { name: "No books here yet" }),
    ).toBeVisible();
    await expect(canvas.getByLabelText("Title")).toBeVisible();
  },
};

export const PopulatedDark: Story = {
  args: { state: "populated", theme: "dark" },
  play: async ({ canvas }) => {
    await expect(
      await canvas.findByRole("heading", { name: book.title }),
    ).toBeVisible();
  },
};

export const TurkishNarrow: Story = {
  args: { state: "populated", language: "tr" },
  globals: { viewport: { value: "legivumNarrow", isRotated: false } },
  play: async ({ canvas }) => {
    await expect(
      await canvas.findByRole("heading", { name: "Kitap ekle" }),
    ).toBeVisible();
  },
};

export const Validation: Story = {
  play: async ({ canvas }) => {
    await canvas.findByRole("heading", { name: "No books here yet" });
    await userEvent.click(canvas.getByRole("button", { name: "Add book" }));
    await expect(canvas.getByLabelText("Title")).toHaveFocus();
  },
};

export const ProgressiveDetails: Story = {
  play: async ({ canvas }) => {
    await canvas.findByRole("heading", { name: "No books here yet" });
    await userEvent.click(canvas.getByText("More edition details"));
    await expect(
      canvas.getByLabelText("Original title (optional)"),
    ).toBeVisible();
    await expect(
      canvas.getByLabelText("Edition number (optional)"),
    ).toBeVisible();
  },
};

export const RetryableCreateError: Story = {
  args: { state: "create-error" },
  play: async ({ canvas }) => {
    await canvas.findByRole("heading", { name: "No books here yet" });
    await userEvent.type(canvas.getByLabelText("Title"), "Poetics");
    await userEvent.click(canvas.getByRole("button", { name: "Add book" }));
    await expect(
      canvas.getByText("The book could not be added. Try again."),
    ).toBeVisible();
  },
};

export const Error: Story = {
  args: { state: "error" },
  play: async ({ canvas }) => {
    await expect(await canvas.findByRole("alert")).toBeVisible();
  },
};

export const Forbidden: Story = {
  args: { state: "forbidden" },
  play: async ({ canvas }) => {
    await expect(
      await canvas.findByRole("heading", {
        name: "This library is unavailable.",
      }),
    ).toBeVisible();
  },
};
