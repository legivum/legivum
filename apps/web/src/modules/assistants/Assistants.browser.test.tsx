import { cleanup, render, screen, within } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { userEvent } from "vitest/browser";
import { HttpResponse, http } from "msw";
import { I18nextProvider } from "react-i18next";
import { createMemoryRouter, RouterProvider } from "react-router";

import { appRoutes } from "../../app/router";
import { createAppI18n } from "../../shared/i18n/i18n";
import { apiWorker } from "../../test/mocks/apiWorker";
import {
  authenticatedMe,
  mockAccount,
  setupStatus,
  unauthenticatedMe,
} from "../../test/mocks/identityHandlers";
import type { AccessKey, AccessKeyDraft } from "./api/accessKeyApi";

const keysPath = "/api/v1/account/access-keys";
const secret = `legivum_key_${"a".repeat(16)}_${"b".repeat(64)}`;
const laptop: AccessKey = {
  id: "00000000-0000-0000-0000-000000000001",
  name: "Laptop",
  hint: "legivum_key_123456…",
  permissions: ["books:read", "notes:read"],
  status: "Active",
  createdAt: "2026-12-01T10:00:00Z",
  expiresAt: "2027-03-01T10:00:00Z",
  lastUsedAt: null,
};

afterEach(() => {
  cleanup();
  window.localStorage.clear();
  window.sessionStorage.clear();
});

async function open(language: "en" | "tr" = "en") {
  const i18n = await createAppI18n({ storage: { getItem: () => language } });
  const router = createMemoryRouter(appRoutes, {
    initialEntries: ["/assistants"],
  });
  render(
    <I18nextProvider i18n={i18n}>
      <RouterProvider router={router} />
    </I18nextProvider>,
  );
}

function listing(
  items: readonly AccessKey[],
  endpoint = "https://books.example/mcp",
) {
  return http.get(keysPath, () => HttpResponse.json({ endpoint, items }));
}

describe("assistants page", () => {
  it("creates a key with places and notes off, and shows it once", async () => {
    const drafts: AccessKeyDraft[] = [];
    apiWorker.use(
      authenticatedMe(),
      listing([]),
      http.post(keysPath, async ({ request }) => {
        expect(request.headers.get("X-CSRF-Token")).toBe(mockAccount.csrfToken);
        drafts.push((await request.json()) as AccessKeyDraft);
        return HttpResponse.json(
          { key: { ...laptop, name: "Claude Code" }, secret },
          { status: 201 },
        );
      }),
    );
    await open();
    await screen.findByText(/No assistant has access yet/);
    await userEvent.click(screen.getByRole("button", { name: "Create key" }));
    const dialog = within(await screen.findByRole("dialog"));
    expect(dialog.getByRole("checkbox", { name: "Books" })).toBeChecked();
    expect(dialog.getByRole("checkbox", { name: "Reading" })).toBeChecked();
    expect(dialog.getByRole("checkbox", { name: "Places" })).not.toBeChecked();
    expect(dialog.getByRole("checkbox", { name: "Notes" })).not.toBeChecked();
    expect(dialog.getByLabelText("Works for")).toHaveValue("90");
    await userEvent.type(dialog.getByLabelText("Your password"), "my password");
    await userEvent.click(dialog.getByRole("button", { name: "Create key" }));

    const command = await screen.findByLabelText("Command for Claude Code");
    expect(command).toHaveValue(
      `claude mcp add --scope user --transport http legivum https://books.example/mcp --header "Authorization: Bearer ${secret}"`,
    );
    expect(screen.getByLabelText("Key alone")).toHaveValue(secret);
    expect(drafts).toEqual([
      {
        name: "Claude Code",
        permissions: ["books:read", "reading:read"],
        expiresInDays: 90,
        password: "my password",
      },
    ]);
    await userEvent.click(screen.getByRole("button", { name: "Done" }));
    expect(screen.queryByDisplayValue(secret)).toBeNull();
    expect(screen.getByText("Claude Code")).toBeVisible();
  });

  it("explains a wrong password and a choice that opens nothing", async () => {
    apiWorker.use(
      authenticatedMe(),
      listing([]),
      http.post(keysPath, () =>
        HttpResponse.json(
          { code: "legivum.identity.password_confirmation_failed" },
          { status: 400 },
        ),
      ),
    );
    await open();
    await userEvent.click(
      await screen.findByRole("button", { name: "Create key" }),
    );
    const dialog = within(await screen.findByRole("dialog"));
    await userEvent.type(dialog.getByLabelText("Your password"), "wrong");
    await userEvent.click(dialog.getByRole("button", { name: "Create key" }));
    expect(await dialog.findByRole("alert")).toHaveTextContent(
      "The password is not correct.",
    );
    expect(dialog.getByLabelText("Your password")).toHaveValue("");

    await userEvent.click(dialog.getByRole("checkbox", { name: "Books" }));
    await userEvent.click(dialog.getByRole("checkbox", { name: "Reading" }));
    await userEvent.click(dialog.getByRole("checkbox", { name: "Notes" }));
    await userEvent.type(dialog.getByLabelText("Your password"), "right");
    await userEvent.click(dialog.getByRole("button", { name: "Create key" }));
    expect(await dialog.findByRole("alert")).toHaveTextContent(
      "Choose Books or Reading.",
    );
  });

  it("revokes only after a second click and keeps the key when it fails", async () => {
    let answer = 500;
    apiWorker.use(
      authenticatedMe(),
      listing([
        laptop,
        { ...laptop, id: "old", name: "Old", status: "Expired" },
      ]),
      http.delete(`${keysPath}/:keyId`, ({ params }) => {
        expect(params.keyId).toBe(laptop.id);
        return answer === 204
          ? new HttpResponse(null, { status: 204 })
          : HttpResponse.json({ code: "x" }, { status: answer });
      }),
    );
    await open();
    expect(await screen.findByText("1 ended key")).toBeVisible();
    await userEvent.click(
      screen.getByRole("button", { name: "Revoke Laptop" }),
    );
    await userEvent.click(screen.getByRole("button", { name: "Revoke now" }));
    expect(await screen.findByText(/could not be revoked/)).toBeVisible();
    answer = 204;
    await userEvent.click(screen.getByRole("button", { name: "Revoke now" }));
    expect(
      await screen.findByText("Laptop no longer has access."),
    ).toBeVisible();
    expect(await screen.findByText("2 ended keys")).toBeVisible();
    expect(screen.queryByRole("button", { name: "Revoke Laptop" })).toBeNull();
  });

  it("says where a local address works, in Turkish", async () => {
    apiWorker.use(authenticatedMe(), listing([], "http://127.0.0.1:8080/mcp"));
    await open("tr");
    expect(
      await screen.findByText(/yalnızca Legivum’un çalıştığı bilgisayarda/),
    ).toBeVisible();
    expect(screen.getByLabelText("Asistanların kullanacağı adres")).toHaveValue(
      "http://127.0.0.1:8080/mcp",
    );
  });

  it("recovers from a failed load and sends a signed-out visitor to sign in", async () => {
    let fail = true;
    apiWorker.use(
      authenticatedMe(),
      http.get(keysPath, () =>
        fail
          ? HttpResponse.json({ code: "x" }, { status: 500 })
          : HttpResponse.json({ endpoint: "https://a.example/mcp", items: [] }),
      ),
    );
    await open();
    expect(await screen.findByRole("alert")).toHaveTextContent(
      "Your keys could not be loaded.",
    );
    fail = false;
    await userEvent.click(screen.getByRole("button", { name: "Try again" }));
    expect(
      await screen.findByText(/No assistant has access yet/),
    ).toBeVisible();

    cleanup();
    apiWorker.use(unauthenticatedMe(), setupStatus(false));
    await open();
    expect(await screen.findByLabelText("Username")).toBeVisible();
  });
});
