import { cleanup, render, screen } from "@testing-library/react";
import { I18nextProvider } from "react-i18next";
import { afterEach, describe, expect, it, vi } from "vitest";
import { userEvent } from "vitest/browser";

import { createAppI18n } from "../../../shared/i18n/i18n";
import { NativeAuthProvider } from "./NativeAuthProvider";

const configureInstance = vi.hoisted(() => vi.fn());

vi.mock("../native/nativeAuthBridge", () => ({
  NativeAuth: {
    getConfiguration: () => Promise.resolve({ hasRefreshToken: false }),
    configureInstance,
  },
}));

afterEach(() => {
  cleanup();
  configureInstance.mockReset();
});

describe("the app's first screen", () => {
  it("asks for an address and suggests none of its own", async () => {
    configureInstance.mockRejectedValue(new Error("not reachable"));
    render(
      <I18nextProvider
        i18n={await createAppI18n({ storage: window.localStorage })}
      >
        <NativeAuthProvider>{null}</NativeAuthProvider>
      </I18nextProvider>,
    );

    const address = await screen.findByLabelText("Instance address");
    expect(address).toHaveValue("");
    expect(address).toHaveAttribute("placeholder", "https://books.example.org");

    // The field is required, so an empty form goes nowhere.
    await userEvent.click(screen.getByRole("button", { name: "Connect" }));
    expect(configureInstance).not.toHaveBeenCalled();

    await userEvent.fill(address, "https://library.example");
    await userEvent.click(screen.getByRole("button", { name: "Connect" }));
    expect(configureInstance).toHaveBeenCalledWith({
      instanceUrl: "https://library.example",
      allowInsecureHttp: false,
    });
  });
});
