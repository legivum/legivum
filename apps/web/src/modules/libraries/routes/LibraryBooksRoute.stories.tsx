import { useMemo } from "react";
import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, userEvent, waitFor, within } from "storybook/test";
import { I18nextProvider } from "react-i18next";
import { MemoryRouter } from "react-router";

import { createLegivumApiClient } from "../../../shared/api/apiClient";
import { createAppI18n } from "../../../shared/i18n/i18n";
import { AuthenticatedLibraryBooks } from "./LibraryBooksRoute";

type StoryState =
  | "empty"
  | "populated"
  | "covered"
  | "error"
  | "forbidden"
  | "create-error"
  | "shared-results"
  | "shared-empty"
  | "shared-error";
type StoryLanguage = "en" | "tr";
type StoryTheme = "light" | "dark";
type StoryProps = Readonly<{
  state: StoryState;
  language: StoryLanguage;
  theme: StoryTheme;
  isInstanceAdmin: boolean;
}>;

const libraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de7";
const sharedEditionId = "01989d56-e1db-7d8f-8f38-4f4b5ec04dfa";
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
  scope: "Local",
  sharedEditionId: null as string | null,
  authors: ["Frederick Copleston"],
  translators: [],
  createdAt: "2026-08-13T13:30:00Z",
};
// One card per catalog state: local and promotable, local and already promoted,
// and a copy bound to a shared edition.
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
    sharedEditionId: "01989d56-e1db-7d8f-8f38-4f4b5ec04df8",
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
    scope: "Shared",
    sharedEditionId: "01989d56-e1db-7d8f-8f38-4f4b5ec04df9",
    authors: ["Homer"],
    translators: ["Emily Wilson"],
  },
];
const sharedEditions = [
  {
    sharedEditionId,
    title: "The Republic",
    subtitle: null,
    isbn: "9780140455113",
    format: "Print",
    authors: ["Plato"],
    translators: ["Desmond Lee"],
  },
  {
    sharedEditionId: "01989d56-e1db-7d8f-8f38-4f4b5ec04dfb",
    title: "The Republic",
    subtitle: "An audio edition",
    isbn: null,
    format: "Audiobook",
    authors: ["Plato"],
    translators: [],
  },
];
function problem(status: number) {
  return Response.json(
    { status, code: "legivum.unavailable", traceId: "story" },
    { status },
  );
}

function createStoryFetch(state: StoryState): typeof globalThis.fetch {
  let cover: Promise<Blob> | undefined;
  return (input, init) => {
    const request = new Request(input, init);
    const url = new URL(request.url);
    if (
      url.pathname.endsWith("/cover") ||
      url.pathname.endsWith("/cover/content")
    ) {
      const present =
        state === "covered" && url.pathname.includes(book.catalogEntryId);
      if (url.pathname.endsWith("/content")) {
        if (!present) return Promise.resolve(problem(404));
        return (cover ??= createStoryCover()).then(
          (blob) =>
            new Response(blob, { headers: { "Content-Type": "image/jpeg" } }),
        );
      }
      return Promise.resolve(
        Response.json({
          revision: present ? 1 : 0,
          present,
          canEdit: true,
          width: present ? 600 : null,
          height: present ? 900 : null,
        }),
      );
    }
    if (url.pathname === "/api/v1/catalog/editions") {
      if (state === "shared-error") return Promise.resolve(problem(503));
      return Promise.resolve(
        Response.json({
          items: state === "shared-results" ? sharedEditions : [],
        }),
      );
    }
    if (state === "error" || state === "forbidden") {
      return Promise.resolve(problem(state === "forbidden" ? 403 : 503));
    }
    if (url.pathname === "/api/v1/to-read/works") {
      return Promise.resolve(
        Response.json({ works: [], recentlyFinished: [] }),
      );
    }
    if (request.method === "GET") {
      return Promise.resolve(
        Response.json({
          items: state === "populated" || state === "covered" ? storyBooks : [],
          nextCursor: null,
        }),
      );
    }
    if (url.pathname.endsWith("/promote")) {
      return Promise.resolve(
        Response.json(
          {
            catalogEntryId: book.catalogEntryId,
            sharedEditionId,
            sharedWorkId: "01989d56-e1db-7d8f-8f38-4f4b5ec04dfc",
          },
          { status: 201 },
        ),
      );
    }
    if (state === "create-error") return Promise.resolve(problem(503));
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

// Original deterministic artwork for test data, encoded by the browser rather
// than copied from an external book cover or relying on a network asset.
function createStoryCover(): Promise<Blob> {
  const canvas = document.createElement("canvas");
  canvas.width = 600;
  canvas.height = 900;
  const context = canvas.getContext("2d");
  if (context === null)
    return Promise.reject(new globalThis.Error("Canvas is unavailable."));
  context.fillStyle = "#24493e";
  context.fillRect(0, 0, 600, 900);
  context.strokeStyle = "#d99a61";
  context.lineWidth = 3;
  context.strokeRect(35, 35, 530, 830);
  context.fillStyle = "#f1eee6";
  context.font = "48px Georgia";
  context.textAlign = "center";
  for (const [index, line] of ["A History", "of Philosophy"].entries())
    context.fillText(line, 300, 260 + index * 65);
  context.font = "28px Georgia";
  context.fillText("Greece and Rome", 300, 420);
  context.fillText("Frederick Copleston", 300, 740);
  return new Promise((resolve, reject) => {
    canvas.toBlob(
      (blob) => {
        if (blob === null)
          reject(new globalThis.Error("Cover encoding failed."));
        else resolve(blob);
      },
      "image/jpeg",
      0.85,
    );
  });
}

function BooksStory({ state, language, theme, isInstanceAdmin }: StoryProps) {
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
      <div className="min-h-screen bg-canvas text-ink" data-theme={theme}>
        <MemoryRouter>
          <AuthenticatedLibraryBooks
            client={client}
            libraryId={libraryId}
            isInstanceAdmin={isInstanceAdmin}
          />
        </MemoryRouter>
      </div>
    </I18nextProvider>
  );
}

const meta = {
  title: "Libraries/Book collection states",
  component: BooksStory,
  args: {
    state: "empty",
    language: "en",
    theme: "light",
    isInstanceAdmin: true,
  },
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

type Canvas = Parameters<NonNullable<Story["play"]>>[0]["canvas"];

// Adding a book starts from the library's "Add book" menu.
async function openAdd(canvas: Canvas, choice: string, menu = "Add book") {
  const [button] = await canvas.findAllByRole("button", { name: menu });
  if (button === undefined) throw new globalThis.Error(`No "${menu}" button.`);
  await userEvent.click(button);
  await userEvent.click(canvas.getByRole("menuitem", { name: choice }));
}

function submitButton(canvas: Canvas) {
  return within(canvas.getByRole("dialog")).getByRole("button", {
    name: "Add book",
  });
}

async function openActions(canvas: Canvas, card: HTMLElement) {
  await userEvent.click(
    within(card).getByRole("button", { name: /^Actions for / }),
  );
  void canvas;
}

export const Empty: Story = {
  play: async ({ canvas }) => {
    await expect(
      await canvas.findByRole("heading", { name: "No books here yet" }),
    ).toBeVisible();
    await openAdd(canvas, "Type the details");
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

export const PrivateCover: Story = {
  args: { state: "covered" },
  play: async ({ canvasElement }) => {
    await waitFor(() =>
      expect(
        canvasElement.querySelector("[data-book-cover] img"),
      ).toBeVisible(),
    );
    await expect(
      canvasElement.querySelectorAll("[data-book-cover] img"),
    ).toHaveLength(1);
  },
};

export const PrivateCoverNarrow: Story = {
  ...PrivateCover,
  args: { state: "covered", language: "tr" },
  globals: { viewport: { value: "legivumNarrow", isRotated: false } },
};

export const TurkishNarrow: Story = {
  args: { state: "populated", language: "tr" },
  globals: { viewport: { value: "legivumNarrow", isRotated: false } },
  play: async ({ canvas }) => {
    await expect(
      await canvas.findByRole("button", { name: "Kitap ekle" }),
    ).toBeVisible();
    await userEvent.click(canvas.getByRole("button", { name: "Kitap ekle" }));
    await expect(
      canvas.getByRole("menuitem", { name: "Ortak katalogdan" }),
    ).toBeVisible();
  },
};

export const Validation: Story = {
  play: async ({ canvas }) => {
    await canvas.findByRole("heading", { name: "No books here yet" });
    await openAdd(canvas, "Type the details");
    await userEvent.click(submitButton(canvas));
    await expect(canvas.getByLabelText("Title")).toHaveFocus();
  },
};

export const ProgressiveDetails: Story = {
  play: async ({ canvas }) => {
    await canvas.findByRole("heading", { name: "No books here yet" });
    await openAdd(canvas, "Type the details");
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
    await openAdd(canvas, "Type the details");
    await userEvent.type(canvas.getByLabelText("Title"), "Poetics");
    await userEvent.click(submitButton(canvas));
    await expect(
      canvas.getByText("The book could not be added. Try again."),
    ).toBeVisible();
  },
};

export const SharedCatalogIdle: Story = {
  args: { state: "shared-results" },
  play: async ({ canvas }) => {
    await canvas.findByRole("heading", { name: "No books here yet" });
    await openAdd(canvas, "From the shared catalog");
    await expect(
      canvas.getByText("Search the shared catalog to see editions here."),
    ).toBeVisible();
    await expect(canvas.queryByRole("button", { name: "Add copy" })).toBeNull();
  },
};

export const SharedCatalogResults: Story = {
  args: { state: "shared-results" },
  play: async ({ canvas }) => {
    await canvas.findByRole("heading", { name: "No books here yet" });
    await openAdd(canvas, "From the shared catalog");
    await userEvent.type(
      canvas.getByLabelText("Search the shared catalog"),
      "The Republic",
    );
    await userEvent.click(canvas.getByRole("button", { name: "Search" }));
    await userEvent.click(
      await canvas.findByRole("radio", { name: /Plato · Print/ }),
    );
    await expect(canvas.getByLabelText("Medium")).toBeDisabled();
    await expect(canvas.getByLabelText("Medium")).toHaveValue("Physical");
    await expect(
      canvas.getByRole("button", { name: "Add copy" }),
    ).toBeEnabled();
  },
};

export const SharedCatalogEmptyNarrow: Story = {
  args: { state: "shared-empty", language: "tr" },
  globals: { viewport: { value: "legivumNarrow", isRotated: false } },
  play: async ({ canvas }) => {
    await canvas.findByRole("heading", { name: "Burada henüz kitap yok" });
    await openAdd(canvas, "Ortak katalogdan", "Kitap ekle");
    await userEvent.type(
      canvas.getByLabelText("Ortak katalogda ara"),
      "Devlet",
    );
    await userEvent.click(canvas.getByRole("button", { name: "Ara" }));
    await expect(
      await canvas.findByText("Bu aramayla eşleşen ortak baskı yok."),
    ).toBeVisible();
  },
};

export const SharedCatalogSearchError: Story = {
  args: { state: "shared-error", theme: "dark" },
  play: async ({ canvas }) => {
    await canvas.findByRole("heading", { name: "No books here yet" });
    await openAdd(canvas, "From the shared catalog");
    await userEvent.type(
      canvas.getByLabelText("Search the shared catalog"),
      "Republic",
    );
    await userEvent.click(canvas.getByRole("button", { name: "Search" }));
    await expect(
      await canvas.findByText(
        "The shared catalog could not be searched. Try again.",
      ),
    ).toBeVisible();
  },
};

export const SharedCatalogQueryValidation: Story = {
  args: { state: "shared-results" },
  play: async ({ canvas }) => {
    await canvas.findByRole("heading", { name: "No books here yet" });
    await openAdd(canvas, "From the shared catalog");
    await userEvent.type(
      canvas.getByLabelText("Search the shared catalog"),
      "a",
    );
    await userEvent.click(canvas.getByRole("button", { name: "Search" }));
    await expect(
      canvas.getByText(
        "Enter between 2 and 100 characters without line breaks.",
      ),
    ).toBeVisible();
    await expect(
      canvas.getByLabelText("Search the shared catalog"),
    ).toHaveFocus();
  },
};

export const PromotionAsInstanceAdmin: Story = {
  args: { state: "populated" },
  play: async ({ canvas }) => {
    const promotable = await canvas.findByRole("article", {
      name: book.title,
    });
    const promoted = canvas.getByRole("article", { name: "Meditations" });
    const shared = canvas.getByRole("article", { name: "The Odyssey" });

    await openActions(canvas, promotable);
    await expect(
      within(promotable).getByRole("menuitem", { name: "Share with catalog" }),
    ).toBeEnabled();
    await userEvent.keyboard("{Escape}");
    await openActions(canvas, promoted);
    await expect(
      within(promoted).queryByRole("menuitem", { name: "Share with catalog" }),
    ).toBeNull();
    await expect(within(promoted).getByText("Shared catalog")).toBeVisible();
    await userEvent.keyboard("{Escape}");
    await openActions(canvas, shared);
    await expect(within(shared).getByText("Shared catalog")).toBeVisible();
    await expect(
      within(shared).queryByRole("menuitem", { name: "Share with catalog" }),
    ).toBeNull();
  },
};

export const PromotionWithoutPermission: Story = {
  args: { state: "populated", isInstanceAdmin: false },
  play: async ({ canvas }) => {
    const card = await canvas.findByRole("article", { name: book.title });
    await openActions(canvas, card);
    await expect(
      canvas.queryByRole("menuitem", { name: "Share with catalog" }),
    ).toBeNull();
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
