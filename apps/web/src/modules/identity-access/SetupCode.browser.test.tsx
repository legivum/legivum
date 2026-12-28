import { cleanup, render, screen } from "@testing-library/react";
import { HttpResponse, http } from "msw";
import { afterEach, expect, it, vi } from "vitest";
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
import { resetSetupTokenForTesting } from "./auth/setupToken";

const warning = /This address is not encrypted/u;

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  resetSetupTokenForTesting();
});

async function openSetup(acceptsCode: boolean) {
  apiWorker.use(unauthenticatedMe(), setupStatus(true, acceptsCode));
  const i18n = await createAppI18n({ storage: window.localStorage });
  await i18n.changeLanguage("en");
  const router = createMemoryRouter(appRoutes, { initialEntries: ["/setup"] });
  render(
    <I18nextProvider i18n={i18n}>
      <RouterProvider router={router} />
    </I18nextProvider>,
  );
}

it("creates the first account with the code from the server's folder", async () => {
  const sent: unknown[] = [];
  apiWorker.use(
    http.post("/api/v1/setup/complete", async ({ request }) => {
      sent.push(await request.json());
      return HttpResponse.json(
        { title: "Setup could not be completed." },
        { status: 400 },
      );
    }),
  );
  await openSetup(true);

  const code = await screen.findByLabelText("Setup code");
  await userEvent.type(code, "ABCDE");
  await userEvent.type(screen.getByLabelText("Username"), "home");
  const password = "correct horse battery";
  await userEvent.type(
    screen.getByLabelText("Password", { exact: true }),
    password,
  );
  await userEvent.type(screen.getByLabelText("Repeat password"), password);
  const submit = screen.getByRole("button", { name: "Create administrator" });
  await userEvent.click(submit);
  expect(await screen.findByText(/Check the setup code/u)).toBeVisible();
  // Something that cannot be a code is not even sent.
  expect(sent).toEqual([]);

  await userEvent.clear(code);
  await userEvent.type(code, "abcde 23456 fghjk 789mn");
  await userEvent.click(submit);
  await vi.waitFor(() => {
    expect(sent).toEqual([
      { credential: "v2.ABCDE23456FGHJK789MN", username: "home", password },
    ]);
  });
});

it("asks for the link where the server wrote no code", async () => {
  await openSetup(false);
  expect(
    await screen.findByText("This setup link is not valid."),
  ).toBeVisible();
  expect(screen.queryByLabelText("Setup code")).toBeNull();
});

it("says so when the address is not encrypted, and blocks nothing", async () => {
  vi.spyOn(window, "isSecureContext", "get").mockReturnValue(false);
  await openSetup(true);
  expect(await screen.findByText(warning)).toBeVisible();
  expect(
    screen.getByRole("button", { name: "Create administrator" }),
  ).toBeEnabled();
});
