import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import { I18nextProvider } from "react-i18next";

import { createAppI18n } from "../../../shared/i18n/i18n";
import {
  EmptyLibraries,
  LibrariesPending,
  LibraryList,
  ListError,
} from "../components/LibraryListStates";

const i18n = await createAppI18n({ storage: { getItem: () => null } });
const items = [
  {
    id: "01989d56-e1db-7d8f-8f38-4f4b5ec04de7",
    name: "Istanbul",
    description: "Books at the Istanbul home",
    role: "Owner",
    createdAt: "2026-08-11T15:30:00Z",
    joinedAt: "2026-08-11T15:30:00Z",
  },
] as const;

function LibrariesStatePreview({
  state,
}: {
  state: "loading" | "empty" | "error" | "populated";
}) {
  return (
    <I18nextProvider i18n={i18n}>
      <div className="mx-auto min-h-96 max-w-3xl bg-canvas p-8 text-ink">
        {state === "loading" ? <LibrariesPending /> : null}
        {state === "empty" ? <EmptyLibraries /> : null}
        {state === "error" ? <ListError onRetry={() => undefined} /> : null}
        {state === "populated" ? <LibraryList items={items} /> : null}
      </div>
    </I18nextProvider>
  );
}

const meta = {
  title: "Libraries/List states",
  component: LibrariesStatePreview,
  args: { state: "populated" },
} satisfies Meta<typeof LibrariesStatePreview>;

export default meta;

type Story = StoryObj<typeof meta>;

export const Populated: Story = {
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("heading", { name: "Istanbul" }),
    ).toBeVisible();
  },
};

export const Empty: Story = {
  args: { state: "empty" },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("heading", { name: "No libraries yet" }),
    ).toBeVisible();
  },
};

export const Loading: Story = {
  args: { state: "loading" },
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("status")).toBeVisible();
  },
};

export const RetryableError: Story = {
  args: { state: "error" },
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("alert")).toBeVisible();
  },
};
