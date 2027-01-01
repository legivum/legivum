import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, expect, it, vi } from "vitest";
import { userEvent } from "vitest/browser";

import {
  handleNativeBack,
  nativeBackEvent,
} from "../platform/nativeBackButton";
import { Menu, MenuItem } from "./Menu";

// A web view older than version 114, on an Android phone that gets no updates.
const popover = Object.getOwnPropertyDescriptor(
  HTMLElement.prototype,
  "popover",
);
const withoutPopovers = () =>
  Reflect.deleteProperty(HTMLElement.prototype, "popover");

afterEach(() => {
  cleanup();
  if (popover !== undefined)
    Object.defineProperty(HTMLElement.prototype, "popover", popover);
});

const show = () => {
  const chosen = vi.fn();
  render(
    <>
      {/* What app/styles.css says about its place. */}
      <style>{".menu { position: fixed; margin: 0; }"}</style>
      <Menu label="More">
        <MenuItem onSelect={chosen}>First</MenuItem>
        <MenuItem
          onSelect={() => {
            chosen("second");
          }}
        >
          Second
        </MenuItem>
      </Menu>
      <p style={{ marginTop: 300 }}>Somewhere else</p>
    </>,
  );
  return { chosen, button: screen.getByRole("button", { name: "More" }) };
};
const first = () => screen.queryByRole("menuitem", { name: "First" });

it.each([
  ["with popovers", () => undefined],
  ["without popovers", withoutPopovers],
])("opens, moves, chooses and closes %s", async (_name, prepare) => {
  prepare();
  const { chosen, button } = show();
  expect(first()).toBeNull();

  await userEvent.click(button);
  await expect.poll(first).toBeVisible();
  expect(button).toHaveAttribute("aria-expanded", "true");
  expect(first()).toHaveFocus();
  // Beside its button, not somewhere in the page.
  const top = first()?.getBoundingClientRect().top ?? 0;
  expect(top - button.getBoundingClientRect().bottom).toBeLessThan(40);

  await userEvent.keyboard("{ArrowDown}{Enter}");
  expect(chosen).toHaveBeenCalledExactlyOnceWith("second");
  await expect.poll(first).toBeNull();
  await expect.poll(() => document.activeElement).toBe(button);

  await userEvent.click(button);
  await expect.poll(first).toBeVisible();
  await userEvent.keyboard("{Escape}");
  await expect.poll(first).toBeNull();

  await userEvent.click(button);
  await expect.poll(first).toBeVisible();
  await userEvent.click(screen.getByText("Somewhere else"));
  await expect.poll(first).toBeNull();
  expect(button).toHaveAttribute("aria-expanded", "false");

  await userEvent.click(button);
  await expect.poll(first).toBeVisible();
  const back = new CustomEvent(nativeBackEvent, { cancelable: true });
  handleNativeBack(back);
  expect(back.defaultPrevented).toBe(true);
  await expect.poll(first).toBeNull();
});
