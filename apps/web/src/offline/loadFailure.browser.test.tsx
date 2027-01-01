import { cleanup, render, screen } from "@testing-library/react";
import { I18nextProvider } from "react-i18next";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import { createAppI18n } from "../shared/i18n/i18n";
import { ConnectionContext } from "./connection";
import { LoadFailure, PartFailure } from "./LoadFailure";

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

const i18n = await createAppI18n();
const page = (isOffline: boolean, onRetry: () => void) => (
  <I18nextProvider i18n={i18n}>
    <ConnectionContext value={isOffline}>
      <LoadFailure title="Not loaded." onRetry={onRetry}>
        <a href="/reading">Reading</a>
      </LoadFailure>
      <PartFailure text="Part not loaded." onRetry={onRetry} />
    </ConnectionContext>
  </I18nextProvider>
);

it("offers to try again only when the server could be asked", () => {
  const onRetry = vi.fn();
  const { rerender } = render(page(false, onRetry));
  expect(screen.getByRole("heading", { name: "Not loaded." })).toBeVisible();
  expect(screen.getAllByRole("button", { name: "Try again" })).toHaveLength(2);

  rerender(page(true, onRetry));
  expect(
    screen.getByRole("heading", { name: "This page needs a connection" }),
  ).toBeVisible();
  expect(screen.getByText("This needs a connection.")).toBeVisible();
  expect(screen.queryByRole("button")).toBeNull();
  expect(screen.getByRole("link", { name: "Reading" })).toBeVisible();
  expect(onRetry).not.toHaveBeenCalled();
});

it("loads by itself when the connection is back, but not for ever", () => {
  const onRetry = vi.fn();
  const { rerender } = render(page(true, onRetry));
  // Others were answered meanwhile: this one alone fails.
  vi.advanceTimersByTime(200);
  rerender(page(false, onRetry));
  expect(onRetry).not.toHaveBeenCalled();

  rerender(page(true, onRetry));
  vi.advanceTimersByTime(5_000);
  rerender(page(false, onRetry));
  expect(onRetry).toHaveBeenCalledTimes(2);
});
