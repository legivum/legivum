import { cleanup, render, screen, waitFor } from "@testing-library/react";
import { useState } from "react";
import { I18nextProvider } from "react-i18next";
import { afterEach, describe, expect, it } from "vitest";
import { userEvent } from "vitest/browser";

import { createAppI18n } from "../i18n/i18n";
import { Dialog } from "../ui/Dialog";
import { Menu, MenuItem } from "../ui/Menu";
import { handleNativeBack, nativeBackEvent } from "./nativeBackButton";

function pressBack(): boolean {
  const event = new CustomEvent(nativeBackEvent, { cancelable: true });
  handleNativeBack(event);
  return event.defaultPrevented;
}

function Screen({ closeDisabled }: Readonly<{ closeDisabled?: boolean }>) {
  const [open, setOpen] = useState(false);
  return (
    <>
      <Menu label="Book actions">
        <MenuItem onSelect={() => undefined}>Edit</MenuItem>
      </Menu>
      <button
        type="button"
        onClick={() => {
          setOpen(true);
        }}
      >
        Add book
      </button>
      {open ? (
        <Dialog
          title="New book"
          closeDisabled={closeDisabled}
          onClose={() => {
            setOpen(false);
          }}
        >
          <p>Form</p>
        </Dialog>
      ) : null}
    </>
  );
}

async function renderScreen(closeDisabled = false) {
  const i18n = await createAppI18n();
  render(
    <I18nextProvider i18n={i18n}>
      <Screen closeDisabled={closeDisabled} />
    </I18nextProvider>,
  );
}

describe("Android back button", () => {
  afterEach(() => {
    cleanup();
  });

  it("leaves navigation to the shell when nothing is open", async () => {
    await renderScreen();
    expect(pressBack()).toBe(false);
  });

  it("closes an open menu first", async () => {
    await renderScreen();
    await userEvent.click(screen.getByRole("button", { name: "Book actions" }));
    expect(screen.getByRole("menuitem", { name: "Edit" })).toBeVisible();

    expect(pressBack()).toBe(true);
    expect(screen.queryByRole("menuitem", { name: "Edit" })).toBeNull();
    expect(pressBack()).toBe(false);
  });

  it("closes an open dialog the way Escape does", async () => {
    await renderScreen();
    await userEvent.click(screen.getByRole("button", { name: "Add book" }));
    expect(screen.getByRole("dialog", { name: "New book" })).toBeVisible();

    expect(pressBack()).toBe(true);
    await waitFor(() => {
      expect(screen.queryByRole("dialog", { name: "New book" })).toBeNull();
    });
    expect(pressBack()).toBe(false);
  });

  it("keeps a busy dialog open but still consumes the press", async () => {
    await renderScreen(true);
    await userEvent.click(screen.getByRole("button", { name: "Add book" }));

    expect(pressBack()).toBe(true);
    expect(screen.getByRole("dialog", { name: "New book" })).toBeVisible();
  });
});
