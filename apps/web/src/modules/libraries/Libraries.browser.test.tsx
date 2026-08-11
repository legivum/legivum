import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { userEvent } from "vitest/browser";
import { I18nextProvider } from "react-i18next";
import { createMemoryRouter, RouterProvider } from "react-router";
import { HttpResponse, http } from "msw";

import { appRoutes } from "../../app/router";
import { createAppI18n } from "../../shared/i18n/i18n";
import { apiWorker } from "../../test/mocks/apiWorker";
import { authenticatedMe } from "../../test/mocks/identityHandlers";

const library = {
  id: "01989d56-e1db-7d8f-8f38-4f4b5ec04de7",
  name: "History of Philosophy",
  description: "Chronological reading library",
  role: "Owner",
  createdAt: "2026-08-11T15:30:00Z",
  joinedAt: "2026-08-11T15:30:00Z",
} as const;

afterEach(() => {
  cleanup();
  window.localStorage.clear();
  document.documentElement.lang = "en";
});

async function renderApplication(storedLanguage?: "en" | "tr") {
  if (storedLanguage !== undefined) {
    window.localStorage.setItem("legivum.language", storedLanguage);
  }
  const i18n = await createAppI18n({ storage: window.localStorage });
  const router = createMemoryRouter(appRoutes, {
    initialEntries: ["/libraries"],
  });
  render(
    <I18nextProvider i18n={i18n}>
      <RouterProvider router={router} />
    </I18nextProvider>,
  );
}

describe("libraries", () => {
  it("shows a loading state and then the empty state", async () => {
    let release!: () => void;
    const gate = new Promise<void>((resolve) => {
      release = resolve;
    });
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries", async () => {
        await gate;
        return HttpResponse.json({ items: [], nextCursor: null });
      }),
    );
    await renderApplication();

    expect(await screen.findByText("Loading libraries…")).toBeVisible();
    release();
    expect(
      await screen.findByRole("heading", { name: "No libraries yet" }),
    ).toBeVisible();
  });

  it("creates a library through the authenticated client and reloads the list", async () => {
    let listCalls = 0;
    let sentCsrf: string | null = null;
    let sentIdempotencyKey: string | null = null;
    let sentBody: unknown;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries", () => {
        listCalls += 1;
        return HttpResponse.json({
          items: listCalls === 1 ? [] : [library],
          nextCursor: null,
        });
      }),
      http.post("/api/v1/libraries", async ({ request }) => {
        sentCsrf = request.headers.get("x-csrf-token");
        sentIdempotencyKey = request.headers.get("idempotency-key");
        sentBody = await request.clone().json();
        return HttpResponse.json(library, { status: 201 });
      }),
    );
    await renderApplication();

    expect(
      await screen.findByRole("heading", { name: "No libraries yet" }),
    ).toBeVisible();
    await userEvent.type(screen.getByLabelText("Library name"), library.name);
    await userEvent.type(
      screen.getByLabelText("Description (optional)"),
      library.description,
    );
    await userEvent.click(
      screen.getByRole("button", { name: "Create library" }),
    );

    expect(
      await screen.findByRole("heading", { name: library.name }),
    ).toBeVisible();
    expect(screen.getByText(library.description)).toBeVisible();
    expect(sentCsrf).toBe("csrf-token-value");
    expect(sentIdempotencyKey).toMatch(
      /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i,
    );
    expect(sentBody).toEqual({
      name: library.name,
      description: library.description,
    });
    expect(listCalls).toBe(2);
  });

  it("renders the empty state and form in Turkish", async () => {
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
    );
    await renderApplication("tr");

    expect(
      await screen.findByRole("heading", { name: "Henüz kütüphane yok" }),
    ).toBeVisible();
    expect(screen.getByLabelText("Kütüphane adı")).toBeVisible();
    expect(document.documentElement).toHaveAttribute("lang", "tr");
  });

  it("validates locally and does not send an empty create request", async () => {
    let createCalls = 0;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
      http.post("/api/v1/libraries", () => {
        createCalls += 1;
        return HttpResponse.json(library, { status: 201 });
      }),
    );
    await renderApplication();
    await screen.findByRole("heading", { name: "No libraries yet" });

    const name = screen.getByLabelText("Library name");
    const description = screen.getByLabelText("Description (optional)");

    await userEvent.click(
      screen.getByRole("button", { name: "Create library" }),
    );

    expect(
      await screen.findByText(/enter a name between 1 and 120/i),
    ).toBeVisible();
    expect(name).toHaveFocus();
    expect(name).toHaveAttribute("aria-invalid", "true");
    expect(name).toHaveAttribute("aria-describedby", "library-name-error");
    expect(createCalls).toBe(0);

    await userEvent.type(name, "a".repeat(121));
    await userEvent.click(
      screen.getByRole("button", { name: "Create library" }),
    );
    expect(createCalls).toBe(0);

    await userEvent.clear(name);
    await userEvent.type(name, "Valid library");
    await userEvent.type(description, "a".repeat(2_001));
    await userEvent.click(
      screen.getByRole("button", { name: "Create library" }),
    );
    expect(
      await screen.findByText(/no more than 2,000 characters/i),
    ).toBeVisible();
    expect(description).toHaveFocus();
    expect(description).toHaveAttribute("aria-invalid", "true");
    expect(description).toHaveAttribute(
      "aria-describedby",
      "library-description-error",
    );
    expect(createCalls).toBe(0);

    name.focus();
    await userEvent.tab();
    expect(screen.getByLabelText("Description (optional)")).toHaveFocus();
    await userEvent.tab();
    expect(
      screen.getByRole("button", { name: "Create library" }),
    ).toHaveFocus();
  });

  it("loads the next cursor page without replacing existing libraries", async () => {
    const secondLibrary = {
      ...library,
      id: "01989d56-e1db-7d8f-8f38-4f4b5ec04de8",
      name: "History of Religions",
    };
    const cursors: (string | null)[] = [];
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries", ({ request }) => {
        const cursor = new URL(request.url).searchParams.get("cursor");
        cursors.push(cursor);
        return HttpResponse.json(
          cursor === null
            ? { items: [library], nextCursor: "next-page" }
            : { items: [secondLibrary], nextCursor: null },
        );
      }),
    );
    await renderApplication();
    await screen.findByRole("heading", { name: library.name });

    await userEvent.click(screen.getByRole("button", { name: "Load more" }));

    expect(
      await screen.findByRole("heading", { name: secondLibrary.name }),
    ).toBeVisible();
    expect(screen.getByRole("heading", { name: library.name })).toBeVisible();
    expect(cursors).toEqual([null, "next-page"]);
  });

  it("reports a retryable list error and recovers", async () => {
    let listCalls = 0;
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries", () => {
        listCalls += 1;
        return listCalls === 1
          ? HttpResponse.json(
              { status: 500, code: "legivum.error", traceId: "trace-test" },
              { status: 500 },
            )
          : HttpResponse.json({ items: [], nextCursor: null });
      }),
    );
    await renderApplication();

    expect(
      await screen.findByRole("heading", {
        name: "Libraries could not be loaded.",
      }),
    ).toBeVisible();
    await userEvent.click(screen.getByRole("button", { name: "Try again" }));

    expect(
      await screen.findByRole("heading", { name: "No libraries yet" }),
    ).toBeVisible();
    expect(listCalls).toBe(2);
  });

  it("returns to sign in when the library session is rejected", async () => {
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries", () =>
        HttpResponse.json(
          {
            status: 401,
            code: "legivum.identity.unauthorized",
            traceId: "trace-test",
          },
          { status: 401 },
        ),
      ),
    );
    await renderApplication();

    expect(
      await screen.findByRole("button", { name: /^sign in$/i }),
    ).toBeVisible();
  });
});
