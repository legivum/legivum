import type { Meta, StoryObj } from "@storybook/react-vite";
import { I18nextProvider } from "react-i18next";
import { expect, fn, userEvent, within } from "storybook/test";

import type { EraseLocalDataOutcome } from "../../../offline/offlineDataContext";
import { createAppI18n } from "../../../shared/i18n/i18n";
import { DeleteLocalDataDialog } from "./DeleteLocalDataDialog";

const enI18n = await createAppI18n({ storage: { getItem: () => null } });
const trI18n = await createAppI18n({ storage: { getItem: () => "tr" } });
const page = within(document.body);
const answers = (outcome: EraseLocalDataOutcome) =>
  fn<(confirmedCount: number) => Promise<EraseLocalDataOutcome>>(() =>
    Promise.resolve(outcome),
  );

const meta = {
  title: "Identity/Delete local data",
  component: DeleteLocalDataDialog,
  args: {
    unsyncedCount: 0,
    onClose: fn(),
    onConfirm: answers({ kind: "erased" }),
    onDeleted: fn(),
  },
  decorators: [
    (Story, context) => (
      <I18nextProvider
        i18n={context.parameters.language === "tr" ? trI18n : enI18n}
      >
        <div className="min-h-96 bg-canvas text-ink">
          <Story />
        </div>
      </I18nextProvider>
    ),
  ],
} satisfies Meta<typeof DeleteLocalDataDialog>;

export default meta;

type Story = StoryObj<typeof meta>;

export const NothingUnsent: Story = {
  play: async ({ args }) => {
    await expect(page.queryByText(/will be lost/u)).toBeNull();
    await expect(args.onConfirm).not.toHaveBeenCalled();
    await userEvent.click(page.getByRole("button", { name: "Delete data" }));
    await expect(args.onConfirm).toHaveBeenCalledWith(0);
    await expect(args.onDeleted).toHaveBeenCalledOnce();
  },
};

export const UnsentChanges: Story = {
  args: { unsyncedCount: 3 },
  play: async () => {
    await expect(page.getByText(/^3 changes haven't been sent/u)).toBeVisible();
  },
};

export const MoreUnsentChanges: Story = {
  args: {
    unsyncedCount: 1,
    onConfirm: answers({ kind: "changed", count: 2 }),
  },
  play: async ({ args }) => {
    await userEvent.click(page.getByRole("button", { name: "Delete data" }));
    await expect(await page.findByRole("alert")).toHaveTextContent(
      /Nothing was deleted/u,
    );
    await expect(page.getByText(/^2 changes haven't been sent/u)).toBeVisible();
    await expect(args.onDeleted).not.toHaveBeenCalled();
    await userEvent.click(page.getByRole("button", { name: "Delete data" }));
    await expect(args.onConfirm).toHaveBeenLastCalledWith(2);
  },
};

export const WaitingForAnotherTab: Story = {
  args: {
    onConfirm: answers({ kind: "blocked" }),
  },
  play: async ({ args }) => {
    await userEvent.click(page.getByRole("button", { name: "Delete data" }));
    await expect(await page.findByRole("alert")).toHaveTextContent(
      /close that tab/u,
    );
    await expect(args.onDeleted).not.toHaveBeenCalled();
  },
};

export const Failed: Story = {
  args: { onConfirm: answers({ kind: "failed" }) },
  play: async () => {
    await userEvent.click(page.getByRole("button", { name: "Delete data" }));
    await expect(await page.findByRole("alert")).toHaveTextContent(
      /couldn't be deleted/u,
    );
    await expect(
      page.getByRole("button", { name: "Delete data" }),
    ).toBeEnabled();
  },
};

export const Turkish: Story = {
  args: { unsyncedCount: 1 },
  parameters: { language: "tr" },
  play: async () => {
    await expect(page.getByRole("dialog")).toBeVisible();
  },
};
