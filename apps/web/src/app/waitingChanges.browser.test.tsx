import { cleanup, render, screen, within } from "@testing-library/react";
import { I18nextProvider } from "react-i18next";
import { afterEach, expect, it, vi } from "vitest";
import { userEvent } from "vitest/browser";

import type { WaitingChange } from "../local/layer/serverLayer";
import {
  ServerLayerContext,
  type ServerLayerValue,
} from "../local/layer/serverLayerContext";
import { createAppI18n } from "../shared/i18n/i18n";
import { WaitingChanges } from "./shell/WaitingChanges";

afterEach(cleanup);

const change: WaitingChange = {
  id: "1",
  operation: "applySyncReadingProgress",
  title: "Işık Bahçesi",
  createdAt: "2026-08-17T12:00:00Z",
  state: "conflict",
  followers: 2,
  place: { unit: "Page", value: 90 },
  placeThere: { unit: "Page", value: 100 },
};

async function show(waiting: readonly WaitingChange[], offline = false) {
  const keep = vi.fn(() => Promise.resolve(false));
  const discard = vi.fn(() => Promise.resolve());
  const layer = { keep, discard } as unknown as ServerLayerValue["layer"];
  const i18n = await createAppI18n();
  render(
    <I18nextProvider i18n={i18n}>
      <ServerLayerContext value={{ layer, waiting, decisions: 0 }}>
        <WaitingChanges offline={offline} />
      </ServerLayerContext>
    </I18nextProvider>,
  );
  return { keep, discard };
}

it("says nothing about a change that is on its way", async () => {
  await show([
    { ...change, state: "waiting", createdAt: new Date().toISOString() },
  ]);
  expect(screen.queryByRole("status")).toBeNull();
});

it("says in one place that there is no connection and what waits", async () => {
  await show([], true);
  expect(await screen.findByRole("status")).toHaveTextContent(/offline/iu);
  expect(screen.queryByRole("button")).toBeNull();
  cleanup();
  await show(
    [
      { ...change, state: "waiting" },
      {
        ...change,
        id: "2",
        state: "waiting",
        createdAt: new Date().toISOString(),
      },
    ],
    true,
  );
  expect(await screen.findByRole("status")).toHaveTextContent(
    "You are offline. 2 changes will be sent once you are connected.",
  );
});

it("asks which one counts, and says when it did not work", async () => {
  const { keep, discard } = await show([
    change,
    {
      ...change,
      id: "2",
      state: "held",
      operation: "startReadingSession",
      place: null,
      placeThere: null,
    },
  ]);
  expect(await screen.findByText("1 change could not be sent.")).toBeVisible();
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
