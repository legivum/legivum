import { useMemo } from "react";
import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, userEvent, within } from "storybook/test";
import { I18nextProvider } from "react-i18next";
import { MemoryRouter } from "react-router";

import { createLegivumApiClient } from "../../../shared/api/apiClient";
import { createAppI18n } from "../../../shared/i18n/i18n";
import { LibrariesPending } from "../components/LibraryListStates";
import { AuthenticatedLibraries } from "./LibrariesRoute";

type StoryState =
  "loading" | "empty" | "populated" | "list-error" | "create-error";

type StoryLanguage = "en" | "tr";
type StoryTheme = "light" | "dark";

type LibrariesStoryProps = Readonly<{
  state: StoryState;
  language: StoryLanguage;
  theme: StoryTheme;
}>;

const englishI18n = await createAppI18n({ storage: { getItem: () => "en" } });
const turkishI18n = await createAppI18n({ storage: { getItem: () => "tr" } });

const populatedItems = [
  {
    id: "01989d56-e1db-7d8f-8f38-4f4b5ec04de7",
    name: "Istanbul",
    description: "Books at the Istanbul home",
    role: "Owner",
    createdAt: "2026-08-11T15:30:00Z",
    joinedAt: "2026-08-11T15:30:00Z",
  },
] as const;

const turkishItems = [
  {
    ...populatedItems[0],
    name: "Felsefe ve düşünce tarihi",
    description:
      "İlkçağ felsefesinden çağdaş düşünceye uzanan, farklı baskıları ve ayrıntılı notları birlikte tuttuğum koleksiyon.",
  },
] as const;

function createStoryFetch(
  state: StoryState,
  language: StoryLanguage,
): typeof globalThis.fetch {
  return (input, init) => {
    const request = new Request(input, init);
    if (request.method === "GET") {
      if (state === "list-error") {
        return Promise.resolve(
          Response.json(
            { status: 503, code: "legivum.unavailable", traceId: "story" },
            { status: 503 },
          ),
        );
      }
      return Promise.resolve(
        Response.json({
          items:
            state === "populated"
              ? language === "tr"
                ? turkishItems
                : populatedItems
              : [],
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

    return Promise.resolve(Response.json(populatedItems[0], { status: 201 }));
  };
}

function LibrariesStory({ state, language, theme }: LibrariesStoryProps) {
  const apiClient = useMemo(
    () =>
      createLegivumApiClient({
        baseUrl: window.location.origin,
        fetch: createStoryFetch(state, language),
      }),
    [language, state],
  );

  return (
    <I18nextProvider i18n={language === "tr" ? turkishI18n : englishI18n}>
      <div className="min-h-screen bg-canvas text-ink" data-theme={theme}>
        {state === "loading" ? (
          <div className="mx-auto max-w-3xl p-8">
            <LibrariesPending />
          </div>
        ) : (
          <MemoryRouter initialEntries={["/libraries"]}>
            <AuthenticatedLibraries client={apiClient} />
          </MemoryRouter>
        )}
      </div>
    </I18nextProvider>
  );
}

const meta = {
  title: "Libraries/Full route states",
  component: LibrariesStory,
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
} satisfies Meta<typeof LibrariesStory>;

export default meta;

type Story = StoryObj<typeof meta>;

async function openCreateDialog(
  canvas: Parameters<NonNullable<Story["play"]>>[0]["canvas"],
  label = "New library",
) {
  const [button] = await canvas.findAllByRole("button", { name: label });
  if (button === undefined) throw new globalThis.Error(`No "${label}" button.`);
  await userEvent.click(button);
}

export const CreateForm: Story = {
  play: async ({ canvas }) => {
    await expect(
      await canvas.findByRole("heading", { name: "No libraries yet" }),
    ).toBeVisible();
    await openCreateDialog(canvas);
    await expect(
      canvas.getByRole("heading", { name: "Create a library" }),
    ).toBeVisible();
  },
};

export const Populated: Story = {
  args: { state: "populated" },
  play: async ({ canvas }) => {
    await expect(
      await canvas.findByRole("heading", { name: "Istanbul" }),
    ).toBeVisible();
  },
};

export const Loading: Story = {
  args: { state: "loading" },
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("status")).toBeVisible();
  },
};

export const RetryableListError: Story = {
  args: { state: "list-error" },
  play: async ({ canvas }) => {
    await expect(await canvas.findByRole("alert")).toBeVisible();
  },
};

export const Validation: Story = {
  play: async ({ canvas }) => {
    await expect(
      await canvas.findByRole("heading", { name: "No libraries yet" }),
    ).toBeVisible();
    await openCreateDialog(canvas);
    await userEvent.click(
      canvas.getByRole("button", { name: "Create library" }),
    );
    const name = canvas.getByLabelText("Library name");
    await expect(name).toHaveFocus();
    await expect(name).toHaveAttribute("aria-invalid", "true");
    await expect(
      canvas.getByText(/between 1 and 120 characters/i),
    ).toBeVisible();
  },
};

export const RetryableCreateError: Story = {
  args: { state: "create-error" },
  play: async ({ canvasElement }) => {
    const canvas = within(canvasElement);
    await expect(
      await canvas.findByRole("heading", { name: "No libraries yet" }),
    ).toBeVisible();
    await openCreateDialog(canvas);
    await userEvent.type(canvas.getByLabelText("Library name"), "Istanbul");
    await userEvent.click(
      canvas.getByRole("button", { name: "Create library" }),
    );
    await expect(
      canvas.getByText("The library could not be created. Try again."),
    ).toBeVisible();
  },
};

export const TurkishNarrow: Story = {
  args: { state: "populated", language: "tr" },
  globals: {
    viewport: { value: "legivumNarrow", isRotated: false },
  },
  play: async ({ canvas, globals }) => {
    await expect(globals.viewport).toEqual({
      value: "legivumNarrow",
      isRotated: false,
    });
    await expect(
      await canvas.findByRole("heading", {
        name: "Felsefe ve düşünce tarihi",
      }),
    ).toBeVisible();
    await expect(
      canvas.getByRole("button", { name: "Yeni kütüphane" }),
    ).toBeVisible();
  },
};

export const DarkDesktop: Story = {
  args: { state: "populated", theme: "dark" },
  play: async ({ canvasElement }) => {
    await expect(
      await within(canvasElement).findByRole("heading", { name: "Istanbul" }),
    ).toBeVisible();
    await expect(canvasElement.firstElementChild).toHaveStyle({
      colorScheme: "dark",
    });
  },
};
