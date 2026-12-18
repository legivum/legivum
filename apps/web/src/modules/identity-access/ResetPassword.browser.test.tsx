import { cleanup, render, screen, waitFor } from "@testing-library/react";
import { HttpResponse, http } from "msw";
import { afterEach, describe, expect, it } from "vitest";
import { userEvent } from "vitest/browser";
import { I18nextProvider } from "react-i18next";
import { createMemoryRouter, RouterProvider } from "react-router";

import { appRoutes } from "../../app/router";
import { createAppI18n } from "../../shared/i18n/i18n";
import { apiWorker } from "../../test/mocks/apiWorker";
import {
  setupStatus,
  unauthenticatedMe,
} from "../../test/mocks/identityHandlers";
import { resetResetTokenForTesting } from "./auth/resetToken";
import { readSetupToken, resetSetupTokenForTesting } from "./auth/setupToken";

const validToken = `v1.${"B".repeat(43)}`;

afterEach(() => {
  cleanup();
  resetResetTokenForTesting();
  resetSetupTokenForTesting();
  window.history.replaceState(null, "", "/");
});

async function openResetLink(fragment: string) {
  window.history.replaceState(null, "", `/reset-password${fragment}`);
  const i18n = await createAppI18n({ storage: window.localStorage });
  await i18n.changeLanguage("en");
  const router = createMemoryRouter(appRoutes, {
    initialEntries: ["/reset-password"],
  });
  render(
    <I18nextProvider i18n={i18n}>
      <RouterProvider router={router} />
    </I18nextProvider>,
  );
}

async function choosePassword(password: string, repeated = password) {
  await userEvent.type(
    screen.getByLabelText("New password", { exact: true }),
    password,
  );
  await userEvent.type(screen.getByLabelText("Repeat new password"), repeated);
  await userEvent.click(
    screen.getByRole("button", { name: "Save new password" }),
  );
}

describe("password reset", () => {
  it("keeps the credential in memory, sends it once and asks to sign in again", async () => {
    let sent: unknown;
    apiWorker.use(
      unauthenticatedMe(),
      setupStatus(false),
      http.post("/api/v1/password-reset/complete", async ({ request }) => {
        sent = await request.json();
        return new HttpResponse(null, { status: 204 });
      }),
    );
    await openResetLink(`#token=${validToken}`);

    expect(
      await screen.findByRole("heading", { name: "Choose a new password" }),
    ).toBeVisible();
    // The fragment is stripped at once and is not mistaken for a setup link.
    expect(window.location.hash).toBe("");
    expect(readSetupToken()).toBeNull();

    await choosePassword("a long new password", "a different password");
    expect(await screen.findByText("Passwords do not match.")).toBeVisible();
    expect(sent).toBeUndefined();

    await userEvent.clear(screen.getByLabelText("Repeat new password"));
    await userEvent.type(
      screen.getByLabelText("Repeat new password"),
      "a long new password",
    );
    await userEvent.click(
      screen.getByRole("button", { name: "Save new password" }),
    );

    expect(
      await screen.findByRole("heading", { name: "Password changed" }),
    ).toBeVisible();
    expect(sent).toEqual({
      credential: validToken,
      password: "a long new password",
    });
    expect(screen.getByRole("link", { name: "Sign in" })).toHaveAttribute(
      "href",
      "/login",
    );
  });

  it("explains a used or expired link and a rate limit", async () => {
    let calls = 0;
    apiWorker.use(
      unauthenticatedMe(),
      setupStatus(false),
      http.post("/api/v1/password-reset/complete", () => {
        calls += 1;
        return HttpResponse.json(
          { code: "x" },
          { status: calls === 1 ? 400 : 429 },
        );
      }),
    );
    await openResetLink(`#token=${validToken}`);
    await screen.findByRole("heading", { name: "Choose a new password" });

    await choosePassword("a long new password");
    expect(await screen.findByRole("alert")).toHaveTextContent(
      /expired, was replaced, or was already used/i,
    );

    await userEvent.click(
      screen.getByRole("button", { name: "Save new password" }),
    );
    expect(await screen.findByRole("alert")).toHaveTextContent(
      /too many attempts/i,
    );
  });

  it("asks for a longer password without spending the link", async () => {
    let calls = 0;
    apiWorker.use(
      unauthenticatedMe(),
      setupStatus(false),
      http.post("/api/v1/password-reset/complete", () => {
        calls += 1;
        return HttpResponse.json(
          { code: "legivum.identity.password_reset_password_invalid" },
          { status: 400 },
        );
      }),
    );
    await openResetLink(`#token=${validToken}`);
    await screen.findByRole("heading", { name: "Choose a new password" });

    // Too short: refused on the device, nothing is sent.
    await choosePassword("short");
    expect(await screen.findByText("Use 12 to 128 characters.")).toBeVisible();
    expect(screen.getByLabelText("New password")).toHaveFocus();
    expect(calls).toBe(0);

    // The server's own check reads the same way, not as an expired link.
    await choosePassword("long enough password 2026");
    await waitFor(() => {
      expect(calls).toBe(1);
    });
    expect(await screen.findByText("Use 12 to 128 characters.")).toBeVisible();
    expect(screen.queryByText(/expired, was replaced/i)).toBeNull();
  });

  it("shows how to get a link when none is present", async () => {
    apiWorker.use(unauthenticatedMe(), setupStatus(false));
    await openResetLink("#token=not-a-credential");

    expect(
      await screen.findByRole("heading", {
        name: "This reset link is not valid.",
      }),
    ).toBeVisible();
    expect(window.location.hash).toBe("");
    expect(screen.getByRole("link", { name: "Sign in" })).toHaveAttribute(
      "href",
      "/login",
    );
  });
});
