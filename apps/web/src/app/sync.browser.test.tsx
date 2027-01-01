import { cleanup, render, screen, within } from "@testing-library/react";
import { I18nextProvider } from "react-i18next";
import { afterEach, expect, it, vi } from "vitest";
import { userEvent } from "vitest/browser";

import type { WaitingChange } from "../local/layer/serverLayer";
import {
  ServerLayerContext,
  type ServerLayerValue,
} from "../local/layer/serverLayerContext";
import { ConnectionContext } from "../offline";
import { createAppI18n } from "../shared/i18n/i18n";
import { OfflineSign } from "./shell/OfflineSign";
import { SyncDialog, SyncNotice } from "./shell/Sync";

afterEach(cleanup);

const HOUR = 60 * 60_000;
const ago = (hours: number) =>
  new Date(Date.now() - hours * HOUR).toISOString();

const change: WaitingChange = {
  id: "1",
  operation: "applySyncReadingProgress",
  title: "Işık Bahçesi",
  createdAt: ago(1),
  state: "waiting",
  isRefused: false,
  followers: 0,
  place: { unit: "Page", value: 90 },
  placeThere: null,
};
const twice: WaitingChange = {
  ...change,
  state: "conflict",
  followers: 2,
  placeThere: { unit: "Page", value: 100 },
};

const PATIENCE = 50;
const i18n = await createAppI18n();

async function show(
  waiting: readonly WaitingChange[],
  {
    isOffline = false,
    isOpen = false,
    recheckSession,
  }: {
    isOffline?: boolean;
    isOpen?: boolean;
    recheckSession?: () => Promise<unknown>;
  } = {},
) {
  const keep = vi.fn(() => Promise.resolve(false));
  const discard = vi.fn(() => Promise.resolve());
  const tryNow = vi.fn(() => Promise.resolve());
  const layer = {
    keep,
    discard,
    tryNow,
  } as unknown as ServerLayerValue["layer"];
  render(
    <I18nextProvider i18n={i18n}>
      <ConnectionContext value={isOffline}>
        <ServerLayerContext
          value={{ layer, waiting, decisions: 0, inStepAt: ago(3) }}
        >
          <OfflineSign />
          <SyncNotice patience={PATIENCE} />
          {isOpen ? (
            <SyncDialog onClose={vi.fn()} recheckSession={recheckSession} />
          ) : null}
        </ServerLayerContext>
      </ConnectionContext>
    </I18nextProvider>,
  );
  // Long enough for a notice that should not come.
  await new Promise((resolve) => setTimeout(resolve, PATIENCE * 4));
  return { keep, discard, tryNow };
}

it("shows only a small sign without a connection, whatever waits", async () => {
  await show([{ ...change, createdAt: ago(72) }], { isOffline: true });
  expect(screen.queryByRole("status")).toBeNull();
  const sign = screen.getByRole("button", { name: "Offline" });
  expect(screen.queryByText(/You can go on reading/u)).toBeNull();
  await userEvent.click(sign);
  expect(sign).toHaveAttribute("aria-expanded", "true");
  expect(screen.getByText(/You can go on reading/u)).toBeVisible();
  await userEvent.keyboard("{Escape}");
  expect(screen.queryByText(/You can go on reading/u)).toBeNull();
});

it("says nothing while changes are on their way, nor of a running timer", async () => {
  await show([
    change,
    { ...change, id: "2", state: "held", createdAt: ago(48) },
  ]);
  expect(screen.queryByRole("status")).toBeNull();
  expect(screen.queryByRole("button")).toBeNull();
});

it("says so when a change waits for more than a day despite a connection", async () => {
  await show([change, { ...change, id: "2", createdAt: ago(25) }]);
  expect(screen.getByRole("status")).toHaveTextContent(
    "1 change has not reached the server for more than a day.",
  );
});

it("gives what waited for days a moment to go once there is a connection", async () => {
  render(
    <I18nextProvider i18n={i18n}>
      <ServerLayerContext
        value={{
          layer: {} as ServerLayerValue["layer"],
          waiting: [{ ...change, createdAt: ago(72) }],
          decisions: 0,
        }}
      >
        <SyncNotice />
      </ServerLayerContext>
    </I18nextProvider>,
  );
  await new Promise((resolve) => setTimeout(resolve, 200));
  expect(screen.queryByRole("status")).toBeNull();
});

it("asks which one stays, and says when it did not work", async () => {
  const { keep, discard } = await show([
    twice,
    {
      ...change,
      id: "2",
      state: "held",
      operation: "startReadingSession",
      place: null,
    },
  ]);
  expect(
    screen.getByText(/1 change was also made elsewhere, differently/u),
  ).toBeVisible();
  await userEvent.click(screen.getByRole("button", { name: "Show" }));
  const dialog = screen.getByRole("dialog");
  expect(within(dialog).getByText("Noted the page")).toBeVisible();
  expect(within(dialog).getAllByText(/^Işık Bahçesi · /u)).toHaveLength(2);
  expect(
    within(dialog).getByText(/You noted “Page 90”. Meanwhile “Page 100”/u),
  ).toBeVisible();
  expect(
    within(dialog).getByText(/2 later changes depend on it/u),
  ).toBeVisible();
  expect(
    within(dialog).getByText(/also runs on another device/u),
  ).toBeVisible();
  await userEvent.click(
    within(dialog).getByRole("button", { name: "Keep mine" }),
  );
  expect(keep).toHaveBeenCalledWith("1");
  expect(await within(dialog).findByRole("alert")).toBeVisible();
  await userEvent.click(
    within(dialog).getByRole("button", { name: "Discard mine" }),
  );
  expect(discard).toHaveBeenCalledWith("1");
});

it("says plainly that a change was refused", async () => {
  const { keep } = await show([
    { ...change, state: "conflict", isRefused: true },
  ]);
  expect(screen.getByRole("status")).toHaveTextContent(
    "1 change was not accepted by the server. It is only on this device.",
  );
  await userEvent.click(screen.getByRole("button", { name: "Show" }));
  const dialog = screen.getByRole("dialog");
  expect(
    within(dialog).getByText(/The server did not accept this/u),
  ).toBeVisible();
  expect(within(dialog).queryByText(/Which one counts/u)).toBeNull();
  await userEvent.click(
    within(dialog).getByRole("button", { name: "Try again" }),
  );
  expect(keep).toHaveBeenCalledWith("1");
});

it("tells when it was last in step, what waits, and tries on demand", async () => {
  const recheckSession = vi.fn(() => Promise.resolve());
  const { tryNow } = await show([change], {
    isOffline: true,
    isOpen: true,
    recheckSession,
  });
  const dialog = screen.getByRole("dialog", { name: "Sync" });
  expect(
    within(dialog).getByText(/Last in step with the server: /u),
  ).toBeVisible();
  expect(
    within(dialog).getByText("1 change waits. It is sent by itself."),
  ).toBeVisible();
  await userEvent.click(
    within(dialog).getByRole("button", { name: "Try now" }),
  );
  expect(recheckSession).toHaveBeenCalledOnce();
  expect(tryNow).toHaveBeenCalledOnce();
  expect(
    await within(dialog).findByText(/The server did not answer/u),
  ).toBeVisible();
});
