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
import type { PermissionArea } from "./permissionAreas";
import type {
  AssistantConnection,
  ConnectionAnswer,
  ConnectionRequest,
} from "./api/connectionApi";

const keysPath = "/api/v1/account/access-keys";
const connectionsPath = "/api/v1/account/assistant-connections";
const requestsPath = "/api/v1/account/assistant-requests";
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

const areas: PermissionArea[] = [
  area("books", ["books:read"]),
  area("categories", ["categories:read"], ["categories:write"], {
    needs: "books",
  }),
  area("places", ["locations:read"], [], { isSensitive: true, needs: "books" }),
  area("readings", ["reading:read"]),
  area("to-read", ["lists:read"], ["lists:write"]),
  area("goal", ["goals:read"]),
  area("notes", ["notes:read", "reading-notes:read"], [], {
    isSensitive: true,
  }),
  // Seen with the readings, so it has nothing of its own to see.
  area("timer", [], ["sessions:write"], { needs: "readings" }),
  // From a server newer than this app.
  area("something-new", ["something-new:read"]),
];

function area(
  name: string,
  see: string[],
  change: string[] = [],
  more: Partial<PermissionArea> = {},
): PermissionArea {
  return { name, see, change, isSensitive: false, needs: null, ...more };
}

/** What is chosen in the row of an area. */
function choices(root: Pick<typeof screen, "getByRole">, name: string) {
  return within(root.getByRole("group", { name: new RegExp(`^${name}`) }));
}

function expectChoice(
  root: Pick<typeof screen, "getByRole">,
  name: string,
  choice: "Off" | "See" | "Change",
) {
  expect(
    choices(root, name).getByRole("button", { pressed: true }),
  ).toHaveTextContent(choice);
}

const claude: AssistantConnection = {
  id: "00000000-0000-0000-0000-000000000002",
  clientName: "Claude",
  clientHost: "claude.ai",
  permissions: ["books:read"],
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

async function open(language: "en" | "tr" = "en", path = "/assistants") {
  const i18n = await createAppI18n({ storage: { getItem: () => language } });
  const router = createMemoryRouter(appRoutes, {
    initialEntries: [path],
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
  return http.get(keysPath, () =>
    HttpResponse.json({ endpoint, items, areas }),
  );
}

function connections(items: readonly AssistantConnection[] = []) {
  return http.get(connectionsPath, () => HttpResponse.json({ items }));
}

describe("assistants page", () => {
  it("creates a key with places and notes off, and shows it once", async () => {
    const drafts: AccessKeyDraft[] = [];
    apiWorker.use(
      authenticatedMe(),
      connections(),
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
    for (const name of ["Books", "Categories", "Readings", "To read"]) {
      expectChoice(dialog, name, "See");
    }
    expectChoice(dialog, "Reading goal", "See");
    expectChoice(dialog, "Places", "Off");
    expectChoice(dialog, "Notes and quotes", "Off");
    expect(dialog.getByText(/it can never delete for good/)).toBeVisible();
    // No button for what does not exist yet, and no unknown name.
    expect(
      choices(dialog, "Books").queryByRole("button", { name: "Change" }),
    ).toBeNull();
    expect(dialog.queryByText(/something-new/)).toBeNull();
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
        permissions: [
          "books:read",
          "categories:read",
          "reading:read",
          "lists:read",
          "goals:read",
        ],
        expiresInDays: 90,
        password: "my password",
      },
    ]);
    await userEvent.click(screen.getByRole("button", { name: "Done" }));
    expect(screen.queryByDisplayValue(secret)).toBeNull();
    expect(screen.getByText("Claude Code")).toBeVisible();
  });

  it("has ready-made choices, and lets what needs another follow it", async () => {
    apiWorker.use(authenticatedMe(), connections(), listing([]));
    await open();
    await userEvent.click(
      await screen.findByRole("button", { name: "Create key" }),
    );
    const dialog = within(await screen.findByRole("dialog"));
    const quick = within(dialog.getByRole("group", { name: "Quick choice" }));
    expect(quick.getByRole("button", { pressed: true })).toHaveTextContent(
      "Read only",
    );

    await userEvent.click(quick.getByRole("button", { name: "My helper" }));
    expectChoice(dialog, "Categories", "Change");
    expectChoice(dialog, "To read", "Change");
    expectChoice(dialog, "Places", "Off");
    expect(dialog.getByText(/show you the plan first/)).toBeVisible();
    await userEvent.click(quick.getByRole("button", { name: "Everything" }));
    expectChoice(dialog, "Places", "See");
    expectChoice(dialog, "Notes and quotes", "See");

    // Without books there is nothing to sort and nothing to find a place for.
    await userEvent.click(
      choices(dialog, "Books").getByRole("button", { name: "Off" }),
    );
    expectChoice(dialog, "Categories", "Off");
    expectChoice(dialog, "Places", "Off");
    expectChoice(dialog, "Readings", "See");
    expect(quick.queryByRole("button", { pressed: true })).toBeNull();
    await userEvent.click(
      choices(dialog, "Categories").getByRole("button", { name: "Change" }),
    );
    expectChoice(dialog, "Books", "See");
  });

  it("makes a key for a bookmark, with the page only when it is added", async () => {
    const drafts: AccessKeyDraft[] = [];
    const withPage = areas.map((item) =>
      item.name === "readings" ? { ...item, change: ["reading:write"] } : item,
    );
    apiWorker.use(
      authenticatedMe(),
      connections(),
      http.get(keysPath, () =>
        HttpResponse.json({
          endpoint: "https://books.example/mcp",
          items: [],
          areas: withPage,
        }),
      ),
      http.post(keysPath, async ({ request }) => {
        drafts.push((await request.json()) as AccessKeyDraft);
        return HttpResponse.json(
          { key: { ...laptop, name: "Bookmark" }, secret },
          { status: 201 },
        );
      }),
    );
    await open();
    await userEvent.click(
      await screen.findByRole("button", { name: "Create key" }),
    );
    const dialog = within(await screen.findByRole("dialog"));
    expect(dialog.getByLabelText("Name")).toHaveValue("Claude Code");
    await userEvent.click(dialog.getByRole("button", { name: "Bookmark" }));
    expectChoice(dialog, "Reading timer", "Change");
    expectChoice(dialog, "Readings", "See");
    expectChoice(dialog, "To read", "See");
    for (const name of ["Books", "Categories", "Reading goal", "Places"]) {
      expectChoice(dialog, name, "Off");
    }
    expect(dialog.getByLabelText("Name")).toHaveValue("Bookmark");

    await userEvent.click(
      choices(dialog, "Readings").getByRole("button", { name: "Change" }),
    );
    expect(dialog.getByLabelText("Name")).toHaveValue("Bookmark");
    await userEvent.type(dialog.getByLabelText("Your password"), "my password");
    await userEvent.click(dialog.getByRole("button", { name: "Create key" }));

    expect(await screen.findByLabelText("Address of Legivum")).toHaveValue(
      "https://books.example",
    );
    expect(screen.getByLabelText("Key alone")).toHaveValue(secret);
    expect(screen.queryByLabelText("Command for Claude Code")).toBeNull();
    expect(drafts[0]?.permissions).toEqual([
      "reading:read",
      "reading:write",
      "lists:read",
      "sessions:write",
    ]);
  });

  it("explains a wrong password and a choice that opens nothing", async () => {
    apiWorker.use(
      authenticatedMe(),
      connections(),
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

    for (const name of ["Books", "Readings", "To read", "Reading goal"]) {
      await userEvent.click(
        choices(dialog, name).getByRole("button", { name: "Off" }),
      );
    }
    await userEvent.type(dialog.getByLabelText("Your password"), "right");
    await userEvent.click(dialog.getByRole("button", { name: "Create key" }));
    expect(await dialog.findByRole("alert")).toHaveTextContent(
      "Let it see at least one thing",
    );
  });

  it("revokes only after a second click and keeps the key when it fails", async () => {
    let answer = 500;
    apiWorker.use(
      authenticatedMe(),
      connections(),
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
      screen.getByRole("button", { name: "Revoke: Laptop" }),
    );
    await userEvent.click(screen.getByRole("button", { name: "Revoke now" }));
    expect(await screen.findByText(/could not be revoked/)).toBeVisible();
    answer = 204;
    await userEvent.click(screen.getByRole("button", { name: "Revoke now" }));
    expect(
      await screen.findByText("Laptop no longer has access."),
    ).toBeVisible();
    expect(await screen.findByText("2 ended keys")).toBeVisible();
    expect(screen.queryByRole("button", { name: "Revoke: Laptop" })).toBeNull();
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
      connections(),
      http.get(keysPath, () =>
        fail
          ? HttpResponse.json({ code: "x" }, { status: 500 })
          : HttpResponse.json({
              endpoint: "https://a.example/mcp",
              items: [],
              areas,
            }),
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

  it("lists signed-in assistants by their address and disconnects one", async () => {
    let items = [claude];
    apiWorker.use(
      authenticatedMe(),
      listing([]),
      http.get(connectionsPath, () => HttpResponse.json({ items })),
      http.delete(`${connectionsPath}/:id`, () => {
        items = [{ ...claude, status: "Revoked" }];
        return new HttpResponse(null, { status: 204 });
      }),
    );
    await open();
    expect(await screen.findByText(/claude\.ai/)).toBeVisible();
    await userEvent.click(
      screen.getByRole("button", { name: "Disconnect: Claude" }),
    );
    await userEvent.click(
      screen.getByRole("button", { name: "Disconnect now" }),
    );
    expect(await screen.findByText("1 ended connection")).toBeVisible();
  });

  it("explains what is missing when Legivum is not open over HTTPS", async () => {
    apiWorker.use(
      authenticatedMe(),
      listing([], "http://192.168.1.20:8080/mcp"),
    );
    await open();
    expect(
      await screen.findByText(/only when Legivum is open at a domain/),
    ).toBeVisible();
  });
});

describe("assistant consent page", () => {
  const asked: ConnectionRequest = {
    clientName: "Claude",
    clientHost: "claude.ai",
    returnHost: "claude.ai",
    returnsToThisDevice: false,
    requestedPermissions: [
      "books:read",
      "reading:read",
      "lists:read",
      "locations:read",
      "notes:read",
      "lists:write",
    ],
    areas,
  };
  const page = "/assistants/connect#request=sealed";

  function review(request: ConnectionRequest = asked) {
    return http.post(`${requestsPath}/review`, async ({ request: sent }) => {
      expect(await sent.json()).toEqual({ request: "sealed" });
      return HttpResponse.json(request);
    });
  }

  it("names the address that asks and sends only what was chosen", async () => {
    const answers: ConnectionAnswer[] = [];
    apiWorker.use(
      authenticatedMe(),
      review(),
      http.post(`${requestsPath}/answer`, async ({ request }) => {
        answers.push((await request.json()) as ConnectionAnswer);
        return HttpResponse.json(
          { code: "legivum.identity.password_confirmation_failed" },
          { status: 400 },
        );
      }),
    );
    await open("en", page);
    expect(
      await screen.findByRole("heading", {
        name: "Let claude.ai read your library?",
      }),
    ).toBeVisible();
    expectChoice(screen, "Places", "Off");
    expectChoice(screen, "Notes and quotes", "Off");
    expect(screen.queryByText(/program on the device/)).toBeNull();
    expect(screen.getByText(/It can change nothing/)).toBeVisible();
    await userEvent.click(
      choices(screen, "To read").getByRole("button", { name: "Change" }),
    );
    expect(
      screen.getByText(/It can change only what you set to Change/),
    ).toBeVisible();
    await userEvent.click(
      choices(screen, "Notes and quotes").getByRole("button", { name: "See" }),
    );
    await userEvent.type(screen.getByLabelText("Your password"), "wrong one");
    await userEvent.click(screen.getByRole("button", { name: "Allow" }));
    expect(await screen.findByRole("alert")).toHaveTextContent(
      "The password is not correct.",
    );
    expect(answers).toEqual([
      {
        request: "sealed",
        allow: true,
        permissions: [
          "books:read",
          "categories:read",
          "reading:read",
          "lists:read",
          "lists:write",
          "goals:read",
          "notes:read",
          "reading-notes:read",
        ],
        expiresInDays: 90,
        password: "wrong one",
      },
    ]);
  });

  it("lets a timer be off or changed, together with the readings", async () => {
    apiWorker.use(authenticatedMe(), review());
    await open("en", page);
    await screen.findByRole("heading", {
      name: "Let claude.ai read your library?",
    });
    const timer = choices(screen, "Reading timer");
    expect(
      timer.getAllByRole("button").map((button) => button.textContent),
    ).toEqual(["Off", "Change"]);
    await userEvent.click(
      choices(screen, "Readings and ratings").getByRole("button", {
        name: "Off",
      }),
    );
    expectChoice(screen, "Reading timer", "Off");
    await userEvent.click(timer.getByRole("button", { name: "Change" }));
    expectChoice(screen, "Reading timer", "Change");
    expectChoice(screen, "Readings and ratings", "See");
    await userEvent.click(
      choices(screen, "Readings and ratings").getByRole("button", {
        name: "Off",
      }),
    );
    expectChoice(screen, "Reading timer", "Off");
  });

  it("offers only what was asked for and warns about a program on this device", async () => {
    apiWorker.use(
      authenticatedMe(),
      review({
        ...asked,
        returnHost: "localhost",
        returnsToThisDevice: true,
        requestedPermissions: ["books:read"],
        areas: [area("books", ["books:read"])],
      }),
    );
    await open("tr", page);
    expect(
      await screen.findByText("Bu, kullandığın cihazdaki bir program."),
    ).toBeVisible();
    expect(screen.getAllByRole("button", { name: "Görsün" })).toHaveLength(1);
    // One thing to choose needs no ready-made choices.
    expect(screen.queryByRole("group", { name: "Hazır seçim" })).toBeNull();
  });

  it("refuses to leave this instance and reports an ended request", async () => {
    apiWorker.use(
      authenticatedMe(),
      review(),
      http.post(`${requestsPath}/answer`, async ({ request }) => {
        expect(await request.json()).toEqual({
          request: "sealed",
          allow: false,
        });
        return HttpResponse.json({ continueAt: "https://evil.example/" });
      }),
    );
    await open("en", page);
    await userEvent.click(
      await screen.findByRole("button", { name: "Don’t allow" }),
    );
    expect(await screen.findByRole("alert")).toHaveTextContent(
      "The answer could not be sent.",
    );

    cleanup();
    apiWorker.use(
      http.post(`${requestsPath}/review`, () =>
        HttpResponse.json({ code: "x" }, { status: 410 }),
      ),
    );
    await open("en", page);
    expect(await screen.findByRole("alert")).toHaveTextContent(
      "This request has ended.",
    );
  });

  it.each([
    ["https", "Assistants cannot sign in here yet."],
    ["client", "This assistant could not be checked."],
    ["busy", "Too many attempts."],
    ["<script>", "This request has ended."],
  ])("explains the problem %s", async (problem, title) => {
    apiWorker.use(authenticatedMe());
    await open(
      "en",
      `/assistants/connect?problem=${encodeURIComponent(problem)}`,
    );
    expect(await screen.findByRole("alert")).toHaveTextContent(title);
  });
});
