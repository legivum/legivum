import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, expect, it, vi } from "vitest";
import { userEvent } from "vitest/browser";
import { I18nextProvider } from "react-i18next";

import { createLegivumApiClient } from "../../../shared/api/apiClient";
import { createAppI18n } from "../../../shared/i18n/i18n";
import { AuthContext, type AuthContextValue } from "../auth/authContext";
import { HomeRoute } from "./HomeRoute";

afterEach(cleanup);

it("offers local instance recovery when the native server is unreachable", async () => {
  const disconnectInstance = vi
    .fn()
    .mockRejectedValueOnce(new Error("storage"));
  const auth: AuthContextValue = {
    status: "error",
    account: null,
    setupTokenPresent: false,
    setupCodeAccepted: false,
    apiClient: createLegivumApiClient({ baseUrl: window.location.origin }),
    mode: "native",
    instanceOrigin: "http://192.168.1.29:8080",
    retry: vi.fn(),
    signIn: () => Promise.resolve("error" as const),
    signInNative: () => Promise.resolve("error" as const),
    configureInstance: () => Promise.resolve("error" as const),
    disconnectInstance,
    completeSetup: () => Promise.resolve("error" as const),
    signOut: () => Promise.resolve("error" as const),
    sessionVerification: "verified",
    pendingRevocation: "none",
    sessionNotice: null,
    dismissSessionNotice: vi.fn(),
    runSessionTransition: (request) => request(null),
    confirmLocalData: () => Promise.resolve("reopen" as const),
  };
  const i18n = await createAppI18n({ storage: window.localStorage });
  await i18n.changeLanguage("en");
  render(
    <I18nextProvider i18n={i18n}>
      <AuthContext value={auth}>
        <HomeRoute authenticated={null} />
      </AuthContext>
    </I18nextProvider>,
  );
  const change = screen.getByRole("button", { name: /another instance/i });
  await userEvent.click(change);
  expect(disconnectInstance).toHaveBeenCalledOnce();
  expect(await screen.findByRole("alert")).toBeVisible();
  expect(change).toBeEnabled();
  disconnectInstance.mockResolvedValueOnce(undefined);
  await userEvent.click(change);
  expect(disconnectInstance).toHaveBeenCalledTimes(2);
});
