import { cleanup, render, screen } from "@testing-library/react";
import { http } from "msw";
import { I18nextProvider } from "react-i18next";
import { createMemoryRouter, RouterProvider } from "react-router";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { userEvent } from "vitest/browser";

import {
  createMemoryBackupFile,
  type BackupFile,
} from "../local/backup/backupFile";
import { LocalBackend } from "../local/localBackend";
import {
  createMemoryDisk,
  createMemoryStore,
  type LocalStore,
} from "../local/localStore";
import { createAppI18n } from "../shared/i18n/i18n";
import { apiWorker } from "../test/mocks/apiWorker";
import { appRoutes } from "./router";

// The app on a phone that has no server and no network.
const phone = vi.hoisted(() => ({
  store: null as unknown as LocalStore,
  file: null as unknown as BackupFile,
  askOutside: vi.fn(),
}));
vi.mock("@capacitor/core", async (original) => ({
  ...(await original<object>()),
  CapacitorHttp: { get: phone.askOutside },
}));
vi.mock("../local/backup/nativeBackupFile", () => ({
  nativeBackupFile: {
    begin: () => phone.file.begin(),
    append: (bytes) => phone.file.append(bytes),
    open: () => phone.file.open(),
    save: (name) => phone.file.save(name),
    pick: () => phone.file.pick(),
    discard: () => phone.file.discard(),
  } satisfies BackupFile,
}));
vi.mock("../shared/platform/runtimePlatform", async (original) => ({
  ...(await original<object>()),
  isNativeAndroidApp: () => true,
}));
vi.mock("../shared/platform/nativeSystemBars", () => ({
  matchSystemBars: () => undefined,
}));
vi.mock("../local/nativeLocalStore", () => ({
  nativeLocalStore: {
    load: () => phone.store.load(),
    commit: (changes) => phone.store.commit(changes),
    replaceAll: (records) => phone.store.replaceAll(records),
    writePicture: (name, picture) => phone.store.writePicture(name, picture),
    readPicture: (name) => phone.store.readPicture(name),
    deletePicture: (name) => phone.store.deletePicture(name),
  } satisfies LocalStore,
}));
vi.mock("../modules/identity-access/native/nativeAuthBridge", () => ({
  NativeAuth: {
    getConfiguration: () =>
      Promise.resolve({ instanceOrigin: null, hasRefreshToken: false }),
  },
}));

const sent = vi.fn();
const unanswered = vi.fn();

beforeEach(() => {
  phone.store = createMemoryStore(createMemoryDisk());
  phone.askOutside.mockReset();
  window.localStorage.removeItem("legivum.bookLookups");
  sent.mockReset();
  unanswered.mockReset();
  vi.spyOn(console, "warn").mockImplementation(unanswered);
  vi.spyOn(navigator, "onLine", "get").mockReturnValue(false);
  apiWorker.use(
    http.all("*/api/*", ({ request }) => {
      sent(`${request.method} ${request.url}`);
      return new Response(null, { status: 500 });
    }),
  );
});
afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
});

/** A library with one book that is being read. */
async function keepABook() {
  const backend = await LocalBackend.open(phone.store);
  await backend.begin();
  const ask = async (path: string, body: unknown) =>
    (await (
      await backend.fetch(`https://localhost/api/v1${path}`, {
        method: "POST",
        body: JSON.stringify(body),
        headers: { "Idempotency-Key": crypto.randomUUID() },
      })
    ).json()) as { id: string; catalogEntryId: string };
  const library = await ask("/libraries", {
    name: "Ev",
    description: null,
    isVisibleOnProfile: false,
  });
  const book = await ask(`/libraries/${library.id}/books`, {
    title: "Işık Bahçesi",
    authors: ["Bir Yazar"],
    format: "Print",
    copyMedium: "Physical",
    hideFromPublic: false,
  });
  const reading = await ask("/readings", {
    targetKind: "LibraryCatalogEntry",
    targetId: book.catalogEntryId,
  });
  return { library: library.id, book: book.id, reading: reading.id };
}

async function open(path: string) {
  const i18n = await createAppI18n();
  const router = createMemoryRouter(appRoutes, { initialEntries: [path] });
  render(
    <I18nextProvider i18n={i18n}>
      <RouterProvider router={router} />
    </I18nextProvider>,
  );
  return router;
}

it("shows only what the phone can do, on every page", async () => {
  const kept = await keepABook();
  const shelf = `/libraries/${kept.library}`;
  for (const [path, heading] of [
    ["/", "Hello"],
    ["/libraries", "Libraries"],
    [`${shelf}/books`, "Ev"],
    [`${shelf}/intake`, "Add books"],
    [`${shelf}/intake#isbn`, "Add books"],
    [`${shelf}/copies/${kept.book}`, "Işık Bahçesi"],
    ["/reading", "Reading"],
    [`/reading/${kept.reading}`, "Işık Bahçesi"],
    ["/reading/notes", "My notes"],
    ["/search", "Find a book"],
    ["/with-a-server", "What a server adds"],
    ["/backup", "Backup"],
  ] as const) {
    await open(path);
    await screen.findByRole("heading", { level: 1, name: heading });
    await expect
      .poll(() => document.querySelector(".pending-state"))
      .toBeNull();
    // Opened or not, a menu's items are in the page.
    for (const name of [
      /categor/iu,
      /catalog/iu,
      /assistants/iu,
      /from a list/iu,
      /members|invit/iu,
      /export/iu,
      /sign out/iu,
      /correct (author|publisher)/iu,
    ])
      for (const role of ["menuitem", "link", "button", "tab"] as const)
        expect(screen.queryByRole(role, { name, hidden: true })).toBeNull();
    cleanup();
  }
  expect(unanswered).not.toHaveBeenCalled();
  expect(sent).not.toHaveBeenCalled();
  expect(phone.askOutside).not.toHaveBeenCalled();
});

const openLibraryKnows = (docs: readonly object[]) => {
  phone.askOutside.mockResolvedValue({
    status: 200,
    headers: { "Content-Type": "application/json" },
    data: { docs },
  });
};

it("asks Open Library only after a yes, and says where a book comes from", async () => {
  const { library } = await keepABook();
  await open(`/libraries/${library}/intake`);
  await screen.findByRole("heading", {
    name: "Look books up on the internet?",
  });
  // Nothing was agreed to, so a number goes on to the form.
  await userEvent.click(screen.getByRole("tab", { name: "Barcode or ISBN" }));
  await userEvent.fill(
    screen.getByRole("textbox", { name: "ISBN" }),
    "9789753638029",
  );
  await userEvent.click(screen.getByRole("button", { name: "Continue" }));
  await screen.findByRole("textbox", { name: "Title" });
  expect(phone.askOutside).not.toHaveBeenCalled();
  cleanup();

  openLibraryKnows([
    {
      title: "Kürk Mantolu Madonna",
      author_name: ["Sabahattin Ali"],
      editions: {
        docs: [{ title: "Kürk Mantolu Madonna", isbn: ["9789753638029"] }],
      },
    },
  ]);
  await open(`/libraries/${library}/intake`);
  await userEvent.click(
    await screen.findByRole("button", { name: "Look books up" }),
  );
  expect(
    screen.queryByRole("heading", { name: "Look books up on the internet?" }),
  ).toBeNull();
  await userEvent.fill(
    screen.getByRole("searchbox", { name: /title or author/u }),
    "kurk mantolu madonna",
  );
  await userEvent.click(screen.getByRole("button", { name: "Search" }));
  const source = await screen.findByRole("link", { name: "Open Library" });
  expect(source.getAttribute("href")).toBe(
    "https://openlibrary.org/isbn/9789753638029",
  );
  expect(phone.askOutside).toHaveBeenCalledTimes(1);
  const [asked] = phone.askOutside.mock.calls[0] as [
    { readonly url: string; readonly headers: Record<string, string> },
  ];
  expect(asked.url).toMatch(/^https:\/\/openlibrary\.org\/search\.json\?q=/u);
  expect(asked.headers["User-Agent"]).toContain("Legivum");
  await userEvent.click(screen.getByRole("button", { name: "Add" }));
  await screen.findByText(/“Kürk Mantolu Madonna” was added/u);
  cleanup();

  // The yes is kept, and can be taken back.
  await open(`/libraries/${library}/intake`);
  await userEvent.click(
    await screen.findByRole("checkbox", {
      name: "Look books up at Open Library",
    }),
  );
  await screen.findByRole("textbox", { name: "Title" });
  expect(phone.askOutside).toHaveBeenCalledTimes(1);
  expect(sent).not.toHaveBeenCalled();
});

it.each([
  ["nothing is found", /Open Library has no such book/u],
  ["there is no connection", /Open Library could not be reached/u],
])("goes on by hand with what was typed when %s", async (when, message) => {
  window.localStorage.setItem("legivum.bookLookups", "on");
  if (when === "nothing is found") openLibraryKnows([]);
  else phone.askOutside.mockRejectedValue(new Error("Unable to resolve host"));
  const { library } = await keepABook();
  await open(`/libraries/${library}/intake`);
  await userEvent.fill(
    await screen.findByRole("searchbox", { name: /title or author/u }),
    "Puslu",
  );
  await userEvent.click(screen.getByRole("button", { name: "Search" }));
  await screen.findByText(message);
  await userEvent.click(
    screen.getByRole("button", { name: "It isn't listed: type the details" }),
  );
  await expect
    .poll(
      () =>
        screen.getByRole<HTMLInputElement>("textbox", { name: "Title" }).value,
    )
    .toBe("Puslu");
  await userEvent.click(screen.getByRole("button", { name: "Add book" }));
  await screen.findByText(/“Puslu” was added/u);
  cleanup();

  // The same for a number that was scanned or typed.
  await open(`/libraries/${library}/intake`);
  await userEvent.click(
    await screen.findByRole("tab", { name: "Barcode or ISBN" }),
  );
  await userEvent.fill(
    screen.getByRole("textbox", { name: "ISBN" }),
    "9789754700114",
  );
  await userEvent.click(screen.getByRole("button", { name: "Find book" }));
  await userEvent.click(
    await screen.findByRole("button", { name: "Continue with this ISBN" }),
  );
  await expect
    .poll(() => screen.getAllByDisplayValue("9789754700114").length)
    .toBeGreaterThan(0);
  expect(sent).not.toHaveBeenCalled();
});

it.each([
  "/assistants",
  "/export",
  "/libraries/01989d56-e1db-7d8f-8f38-4f4b5ec04de7/invitations",
  // With it the list of earlier imports and how to undo them.
  "/libraries/01989d56-e1db-7d8f-8f38-4f4b5ec04de7/import",
])("explains instead of opening %s", async (path) => {
  await keepABook();
  const router = await open(path);
  await screen.findByRole("heading", { name: "What a server adds" });
  expect(router.state.location.pathname).toBe("/with-a-server");
});

it("starts on the phone and keeps a book that is typed in", async () => {
  await open("/");
  await userEvent.click(
    await screen.findByRole("button", { name: "On this phone" }),
  );
  await screen.findByRole("heading", { name: "Hello" });
  cleanup();

  const { library } = await keepABook();
  await open(`/libraries/${library}/intake`);
  await userEvent.fill(
    await screen.findByRole("textbox", { name: "Title" }),
    "Çorak Ülke",
  );
  await userEvent.click(screen.getByRole("button", { name: "Add book" }));
  await screen.findByText(/“Çorak Ülke” was added/u);
  cleanup();

  await open(`/libraries/${library}/books`);
  await screen.findByRole("link", { name: /Çorak Ülke/u });
  expect(unanswered).not.toHaveBeenCalled();
  expect(sent).not.toHaveBeenCalled();
});

it("times a session, and keeps its note", async () => {
  const { reading } = await keepABook();
  await open(`/reading/${reading}`);
  await userEvent.click(
    await screen.findByRole("button", { name: "Start session" }),
  );
  await screen.findByRole("timer");
  await userEvent.click(screen.getByRole("button", { name: "Stop session" }));
  await userEvent.fill(
    await screen.findByLabelText("Session note (optional)"),
    "Metroda",
  );
  await userEvent.click(screen.getByRole("button", { name: "Save" }));
  await expect
    .poll(async () =>
      (await phone.store.load()).some(
        ({ collection, body }) =>
          collection === "session" && body.includes("Metroda"),
      ),
    )
    .toBe(true);
  expect(unanswered).not.toHaveBeenCalled();
  expect(sent).not.toHaveBeenCalled();
});

it("keeps a note and a goal, and finds the note again", async () => {
  const { reading } = await keepABook();
  await open(`/reading/${reading}`);
  await userEvent.click(
    await screen.findByRole("button", { name: "Add a note" }),
  );
  await userEvent.fill(
    await screen.findByRole("textbox", { name: /Your thoughts/u }),
    "Işık güzel",
  );
  await userEvent.click(screen.getByRole("button", { name: "Save the note" }));
  await screen.findByText("Işık güzel");
  cleanup();

  await open("/reading/notes?q=isik");
  await screen.findByText("Işık güzel");
  cleanup();

  await open("/reading");
  await userEvent.click(
    await screen.findByRole("button", { name: /Set a goal for/u }),
  );
  await userEvent.fill(await screen.findByRole("spinbutton"), "12");
  await userEvent.click(screen.getByRole("button", { name: "Save goal" }));
  await screen.findByText(/0 of 12 books/u);
  expect(unanswered).not.toHaveBeenCalled();
  expect(sent).not.toHaveBeenCalled();
});

it("keeps reading progress at once, without a network", async () => {
  const { reading } = await keepABook();
  await open(`/reading/${reading}`);
  await userEvent.fill(
    await screen.findByRole("spinbutton", { name: "Progress" }),
    "42",
  );
  await userEvent.click(screen.getByRole("button", { name: "Save progress" }));
  await screen.findByText("Saved.");
  await expect
    .poll(async () =>
      (await phone.store.load()).some(
        ({ collection, body }) =>
          collection === "reading" && body.includes('"value":42'),
      ),
    )
    .toBe(true);
});

it("saves a backup and begins with it on another phone", async () => {
  await keepABook();
  const { file, saved } = createMemoryBackupFile();
  phone.file = file;
  await open("/backup");
  await userEvent.click(
    await screen.findByRole("button", { name: "Save a backup" }),
  );
  await screen.findByText("The backup was saved: 1 book.");
  await screen.findByText(/^Last backup: .* 0 books added since\.$/u);
  cleanup();

  const [[name, bytes] = ["", undefined]] = saved;
  expect(name).toMatch(/^legivum-backup-\d{4}-\d\d-\d\d\.zip$/u);
  phone.file = createMemoryBackupFile(bytes).file;
  phone.store = createMemoryStore(createMemoryDisk());
  await open("/");
  await userEvent.click(
    await screen.findByRole("button", { name: "Choose a backup file" }),
  );
  await screen.findByText(/: 1 book and 0 photos\.$/u);
  await userEvent.click(
    screen.getByRole("button", { name: "Bring the books back" }),
  );
  await screen.findByRole("heading", { name: "Hello" });
  await screen.findByRole("link", { name: /Ev/u });
});

it("says what a backup would replace, and refuses a damaged one", async () => {
  await keepABook();
  const before = await phone.store.load();
  const { file, saved } = createMemoryBackupFile();
  const backend = await LocalBackend.open(phone.store);
  await backend.backUp(file, () => "good");
  const good = saved.get("good") ?? new Uint8Array(0);

  phone.file = createMemoryBackupFile(good.slice(0, good.length - 9)).file;
  await open("/backup");
  const choose = await screen.findByRole("button", {
    name: "Choose a backup file",
  });
  await userEvent.click(choose);
  await screen.findByText(/This file is damaged/u);

  phone.file = createMemoryBackupFile(good).file;
  await userEvent.click(choose);
  await screen.findByText(/takes the place of everything .*\(1 book\)/u);
  await userEvent.click(screen.getByRole("button", { name: "Cancel" }));
  expect((await phone.store.load()).length).toBe(before.length);
});

it("reminds of a backup once many books have none", async () => {
  const { library } = await keepABook();
  const backend = await LocalBackend.open(phone.store);
  await open("/");
  await screen.findByRole("heading", { name: "Hello" });
  expect(screen.queryByRole("link", { name: "Save a backup" })).toBeNull();
  cleanup();
  for (let index = 0; index < 19; index += 1)
    await backend.fetch(`https://localhost/api/v1/libraries/${library}/books`, {
      method: "POST",
      body: JSON.stringify({
        title: `Kitap ${index.toString()}`,
        format: "Print",
        copyMedium: "Physical",
        hideFromPublic: false,
      }),
      headers: { "Idempotency-Key": crypto.randomUUID() },
    });
  await open("/");
  await screen.findByText(/^20 books are on this phone only/u);
});
