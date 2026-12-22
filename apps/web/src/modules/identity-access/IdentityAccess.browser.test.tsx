import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { userEvent } from "vitest/browser";
import { HttpResponse, http } from "msw";
import { I18nextProvider } from "react-i18next";
import { createMemoryRouter, RouterProvider } from "react-router";

import { createAppI18n } from "../../shared/i18n/i18n";
import { appRoutes } from "../../app/router";
import { apiWorker } from "../../test/mocks/apiWorker";
import {
  authenticatedMe,
  erroringMe,
  loginInvalid,
  loginRateLimited,
  loginSucceeds,
  logoutFails,
  logoutSucceeds,
  mockAccount,
  setupCompletes,
  setupRejected,
  setupStatus,
  unauthenticatedMe,
} from "../../test/mocks/identityHandlers";
import { readSetupToken, resetSetupTokenForTesting } from "./auth/setupToken";

const validToken = `v1.${"A".repeat(43)}`;

function clearFragment() {
  window.history.replaceState(null, "", window.location.pathname);
}

beforeEach(() => {
  resetSetupTokenForTesting();
  clearFragment();
});

afterEach(() => {
  cleanup();
  window.localStorage.clear();
  window.sessionStorage.clear();
  clearFragment();
  document.documentElement.lang = "en";
});

async function renderApplication(path = "/", storedLanguage?: "en" | "tr") {
  if (storedLanguage !== undefined) {
    window.localStorage.setItem("legivum.language", storedLanguage);
  }
  const i18n = await createAppI18n({ storage: window.localStorage });
  const router = createMemoryRouter(appRoutes, { initialEntries: [path] });
  render(
    <I18nextProvider i18n={i18n}>
      <RouterProvider router={router} />
    </I18nextProvider>,
  );
}

describe("identity access bootstrap", () => {
  it("shows the loading state while the session is resolved", async () => {
    apiWorker.use(unauthenticatedMe(), setupStatus(false));
    await renderApplication("/login");

    // The loading state is present synchronously, before the bootstrap settles.
    expect(screen.getByRole("status")).toHaveTextContent(
      /checking your session/i,
    );
    // Let the bootstrap finish so no request leaks into the next test.
    await screen.findByRole("button", { name: /^sign in$/i });
  });

  it("redirects an authenticated visit to the signed-in shell", async () => {
    apiWorker.use(authenticatedMe());
    await renderApplication("/");

    expect(
      await screen.findByRole("heading", { name: /hello, FirstAdmin/i }),
    ).toBeVisible();
    await userEvent.click(screen.getByRole("button", { name: "Account" }));
    expect(screen.getByText(/instance administrator/i)).toBeVisible();
  });

  it("surfaces a recoverable error and retries on demand", async () => {
    apiWorker.use(erroringMe());
    await renderApplication("/");

    expect(
      await screen.findByRole("heading", { name: /something went wrong/i }),
    ).toBeVisible();

    apiWorker.use(authenticatedMe());
    await userEvent.click(screen.getByRole("button", { name: /try again/i }));

    expect(
      await screen.findByRole("heading", { name: /hello, FirstAdmin/i }),
    ).toBeVisible();
  });
});

describe("first administrator setup", () => {
  it("does not submit until the repeated password matches", async () => {
    window.location.hash = `#token=${validToken}`;
    let submitted = false;
    apiWorker.use(
      unauthenticatedMe(),
      setupStatus(true),
      setupCompletes(() => {
        submitted = true;
      }),
    );
    await renderApplication("/setup");

    await userEvent.type(
      await screen.findByLabelText("Username"),
      "FirstAdmin",
    );
    await userEvent.type(
      screen.getByLabelText("Password", { exact: true }),
      "correct horse battery staple",
    );
    const repeatedPassword = screen.getByLabelText("Repeat password");
    await userEvent.type(repeatedPassword, "different horse battery staple");
    await userEvent.click(
      screen.getByRole("button", { name: /create administrator/i }),
    );

    expect(await screen.findByText("Passwords do not match.")).toBeVisible();
    expect(submitted).toBe(false);
    expect(repeatedPassword).toHaveFocus();

    await userEvent.clear(repeatedPassword);
    await userEvent.type(repeatedPassword, "correct horse battery staple");
    await userEvent.click(
      screen.getByRole("button", { name: /create administrator/i }),
    );
    expect(
      await screen.findByRole("heading", { name: /hello, FirstAdmin/i }),
    ).toBeVisible();
    expect(submitted).toBe(true);
  });

  it("completes setup from a memory-only fragment token and clears the URL", async () => {
    window.location.hash = `#token=${validToken}`;
    let sentCredential: unknown;
    apiWorker.use(
      unauthenticatedMe(),
      setupStatus(true),
      setupCompletes((body) => {
        sentCredential = (body as { credential?: string }).credential;
      }),
    );
    await renderApplication("/setup");

    const form = await screen.findByRole("heading", {
      name: /create the first administrator/i,
    });
    expect(form).toBeVisible();
    // The fragment is stripped immediately after the single parse.
    expect(window.location.hash).toBe("");

    await userEvent.type(screen.getByLabelText(/username/i), "FirstAdmin");
    await userEvent.type(
      screen.getByLabelText("Password", { exact: true }),
      "correct horse battery staple",
    );
    await userEvent.type(
      screen.getByLabelText("Repeat password"),
      "correct horse battery staple",
    );
    await userEvent.click(
      screen.getByRole("button", { name: /create administrator/i }),
    );

    expect(
      await screen.findByRole("heading", { name: /hello, FirstAdmin/i }),
    ).toBeVisible();
    expect(sentCredential).toBe(validToken);

    // The token never lands in web storage.
    expect(window.localStorage.getItem("token")).toBeNull();
    expect(readAllStorage()).not.toContain(validToken);
  });

  it("erases the setup credential from process memory after success", async () => {
    window.location.hash = `#token=${validToken}`;
    apiWorker.use(unauthenticatedMe(), setupStatus(true), setupCompletes());
    await renderApplication("/setup");

    await userEvent.type(
      await screen.findByLabelText(/username/i),
      "FirstAdmin",
    );
    await userEvent.type(
      screen.getByLabelText("Password", { exact: true }),
      "correct horse battery staple",
    );
    await userEvent.type(
      screen.getByLabelText("Repeat password"),
      "correct horse battery staple",
    );
    await userEvent.click(
      screen.getByRole("button", { name: /create administrator/i }),
    );
    await screen.findByRole("heading", { name: /hello, FirstAdmin/i });

    // Every retained in-process copy of the one-time credential is gone: the
    // module cache is null, the fragment stays cleared, and storage is empty.
    expect(readSetupToken()).toBeNull();
    expect(window.location.hash).toBe("");
    expect(readAllStorage()).not.toContain(validToken);
  });

  it("shows the invalid-link state when no token is present", async () => {
    apiWorker.use(unauthenticatedMe(), setupStatus(true));
    await renderApplication("/setup");

    expect(
      await screen.findByRole("heading", {
        name: /this setup link is not valid/i,
      }),
    ).toBeVisible();
    expect(
      screen.queryByRole("button", { name: /create administrator/i }),
    ).toBeNull();
  });

  it("reports an expired or invalid submission without leaving setup", async () => {
    window.location.hash = `#token=${validToken}`;
    apiWorker.use(unauthenticatedMe(), setupStatus(true), setupRejected());
    await renderApplication("/setup");

    await userEvent.type(
      await screen.findByLabelText(/username/i),
      "FirstAdmin",
    );
    await userEvent.type(
      screen.getByLabelText("Password", { exact: true }),
      "correct horse battery staple",
    );
    await userEvent.type(
      screen.getByLabelText("Repeat password"),
      "correct horse battery staple",
    );
    await userEvent.click(
      screen.getByRole("button", { name: /create administrator/i }),
    );

    expect(await screen.findByRole("alert")).toHaveTextContent(
      /the link may have expired/i,
    );
    expect(
      screen.getByRole("heading", { name: /create the first administrator/i }),
    ).toBeVisible();
  });
});

describe("sign in", () => {
  it("signs in and reaches the authenticated shell", async () => {
    apiWorker.use(unauthenticatedMe(), setupStatus(false), loginSucceeds());
    await renderApplication("/login");

    await userEvent.type(
      await screen.findByLabelText(/username/i),
      "FirstAdmin",
    );
    await userEvent.type(
      screen.getByLabelText(/password/i),
      "correct horse battery staple",
    );
    await userEvent.click(screen.getByRole("button", { name: /^sign in$/i }));

    expect(
      await screen.findByRole("heading", { name: /hello, FirstAdmin/i }),
    ).toBeVisible();
  });

  it("shows a uniform error for invalid credentials", async () => {
    apiWorker.use(unauthenticatedMe(), setupStatus(false), loginInvalid());
    await renderApplication("/login");

    await userEvent.type(
      await screen.findByLabelText(/username/i),
      "FirstAdmin",
    );
    await userEvent.type(screen.getByLabelText(/password/i), "wrong-password");
    await userEvent.click(screen.getByRole("button", { name: /^sign in$/i }));

    expect(await screen.findByRole("alert")).toHaveTextContent(
      /username or password is incorrect/i,
    );
  });

  it("communicates rate limiting", async () => {
    apiWorker.use(unauthenticatedMe(), setupStatus(false), loginRateLimited());
    await renderApplication("/login");

    await userEvent.type(
      await screen.findByLabelText(/username/i),
      "FirstAdmin",
    );
    await userEvent.type(screen.getByLabelText(/password/i), "wrong-password");
    await userEvent.click(screen.getByRole("button", { name: /^sign in$/i }));

    expect(await screen.findByRole("alert")).toHaveTextContent(
      /too many attempts/i,
    );
  });

  it("moves focus through the fields with the keyboard", async () => {
    apiWorker.use(unauthenticatedMe(), setupStatus(false));
    await renderApplication("/login");

    const username = await screen.findByLabelText(/username/i);
    username.focus();
    expect(username).toHaveFocus();
    await userEvent.tab();
    expect(screen.getByLabelText(/password/i)).toHaveFocus();
    await userEvent.tab();
    expect(screen.getByRole("button", { name: /^sign in$/i })).toHaveFocus();
  });
});

async function signOutFromAccountMenu() {
  await userEvent.click(screen.getByRole("button", { name: "Account" }));
  await userEvent.click(screen.getByRole("menuitem", { name: /^sign out$/i }));
}

describe("sign out", () => {
  it("revokes the session with the memory-only CSRF token", async () => {
    let sentCsrf: string | null = "unset";
    apiWorker.use(
      authenticatedMe(),
      setupStatus(false),
      logoutSucceeds((csrf) => {
        sentCsrf = csrf;
      }),
    );
    await renderApplication("/");

    await screen.findByRole("heading", { name: /hello, FirstAdmin/i });
    await signOutFromAccountMenu();

    expect(
      await screen.findByRole("button", { name: /^sign in$/i }),
    ).toBeVisible();
    expect(sentCsrf).toBe("csrf-token-value");
  });

  it("signs out on this device when the server cannot confirm it", async () => {
    apiWorker.use(authenticatedMe(), setupStatus(false), logoutFails());
    await renderApplication("/");

    await screen.findByRole("heading", { name: /hello, FirstAdmin/i });
    await signOutFromAccountMenu();

    expect(await screen.findByRole("alert")).toHaveTextContent(
      /signed out on this device/i,
    );
    expect(
      await screen.findByRole("button", { name: /^sign in$/i }),
    ).toBeVisible();
    expect(
      screen.getByText(/previous session isn.t closed on the server/i),
    ).toBeVisible();
  });

  it("closes the earlier session before signing in again", async () => {
    const order: string[] = [];
    apiWorker.use(authenticatedMe(), setupStatus(false), logoutFails());
    await renderApplication("/");
    await screen.findByRole("heading", { name: /hello, FirstAdmin/i });
    await signOutFromAccountMenu();
    await screen.findByRole("button", { name: /^sign in$/i });

    // Still failing: nothing is signed in and the reader learns why.
    let logins = 0;
    apiWorker.use(
      http.post("/api/v1/auth/login", () => {
        logins += 1;
        order.push("login");
        return HttpResponse.json(mockAccount);
      }),
    );
    await userEvent.fill(screen.getByLabelText(/username/i), "FirstAdmin");
    await userEvent.fill(screen.getByLabelText(/^password$/i), "a password");
    await userEvent.click(screen.getByRole("button", { name: /^sign in$/i }));
    expect(await screen.findByText(/so you can.t sign in/i)).toBeVisible();
    expect(logins).toBe(0);

    apiWorker.use(
      logoutSucceeds((csrf) => {
        order.push(`logout ${csrf ?? ""}`);
      }),
    );
    await userEvent.click(screen.getByRole("button", { name: /^sign in$/i }));
    expect(
      await screen.findByRole("heading", { name: /hello, FirstAdmin/i }),
    ).toBeVisible();
    expect(order).toEqual(["logout csrf-token-value", "login"]);
  });
});

describe("localization", () => {
  it("renders the login screen in Turkish", async () => {
    apiWorker.use(unauthenticatedMe(), setupStatus(false));
    await renderApplication("/login", "tr");

    expect(
      await screen.findByRole("heading", { name: "Giriş yap" }),
    ).toBeVisible();
    expect(screen.getByLabelText("Kullanıcı adı")).toBeVisible();
    expect(document.documentElement).toHaveAttribute("lang", "tr");
  });

  it("renders the setup screen in Turkish", async () => {
    window.location.hash = `#token=${validToken}`;
    apiWorker.use(unauthenticatedMe(), setupStatus(true));
    await renderApplication("/setup", "tr");

    expect(
      await screen.findByRole("heading", { name: "İlk yöneticiyi oluştur" }),
    ).toBeVisible();
    expect(
      screen.getByRole("button", { name: "Yöneticiyi oluştur" }),
    ).toBeVisible();
  });
});

function readAllStorage(): string {
  const parts: string[] = [];
  for (const storage of [window.localStorage, window.sessionStorage]) {
    for (let index = 0; index < storage.length; index += 1) {
      const key = storage.key(index);
      if (key !== null) {
        parts.push(key, storage.getItem(key) ?? "");
      }
    }
  }
  return parts.join(" ");
}
