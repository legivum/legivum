import { cleanup, render, screen, within } from "@testing-library/react";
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
import { MOVE_ORIGIN, MoveTestServer, PICTURE } from "../local/test/moveServer";
import { askerOf, fillPhone } from "../local/test/phoneBooks";
import { createAppI18n } from "../shared/i18n/i18n";
import { apiWorker } from "../test/mocks/apiWorker";
import { appRoutes } from "./router";

// The whole app on a phone without a server, with one it can sign in to.
const phone = vi.hoisted(() => ({
  store: null as unknown as LocalStore,
  file: null as unknown as BackupFile,
  origin: undefined as string | undefined,
  isSignedIn: false,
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
vi.mock("../local/nativeLocalStore", () => {
  const nativeLocalStore: LocalStore = {
    load: () => phone.store.load(),
    commit: (changes) => phone.store.commit(changes),
    replaceAll: (records) => phone.store.replaceAll(records),
    writePicture: (name, picture) => phone.store.writePicture(name, picture),
    readPicture: (name) => phone.store.readPicture(name),
    deletePicture: (name) => phone.store.deletePicture(name),
  };
  return {
    nativeLocalStore,
    nativeAccountStore: () => createMemoryStore(createMemoryDisk()),
  };
});
vi.mock("../modules/identity-access/native/nativeAuthBridge", () => {
  const token = () =>
    Promise.resolve(
      phone.isSignedIn
        ? { authenticated: true, accessToken: "token", expiresAtMillis: 1e15 }
        : { authenticated: false },
    );
  return {
    NativeAuth: {
      getConfiguration: () =>
        Promise.resolve({
          instanceOrigin: phone.origin,
          hasRefreshToken: phone.isSignedIn,
        }),
      configureInstance: ({ instanceUrl }: { instanceUrl: string }) => {
        if (!instanceUrl.startsWith("https://server.test"))
          return Promise.reject(new Error("No server."));
        phone.origin = "https://server.test";
        return Promise.resolve({ instanceOrigin: phone.origin });
      },
      authorize: () => {
        phone.isSignedIn = true;
        return token();
      },
      getAccessToken: token,
      logout: () => {
        phone.isSignedIn = false;
        return Promise.resolve();
      },
      disconnectInstance: () => {
        phone.origin = undefined;
        return Promise.resolve();
      },
    },
  };
});

let server: MoveTestServer;

beforeEach(async () => {
  phone.store = createMemoryStore(createMemoryDisk());
  phone.file = createMemoryBackupFile().file;
  phone.origin = undefined;
  phone.isSignedIn = false;
  server = await MoveTestServer.start();
  apiWorker.use(
    http.all(`${MOVE_ORIGIN}/api/v1/*`, ({ request }) =>
      new URL(request.url).pathname === "/api/v1/auth/me"
        ? Response.json({
            accountId: "01989d56-e1db-7d8f-8f38-000000000001",
            username: "Deniz",
            isInstanceAdmin: false,
            csrfToken: "",
          })
        : server.fetch(request).catch(() => Response.error()),
    ),
  );
});
afterEach(() => {
  cleanup();
});

async function openApp(path: string) {
  const i18n = await createAppI18n();
  render(
    <I18nextProvider i18n={i18n}>
      <RouterProvider
        router={createMemoryRouter(appRoutes, { initialEntries: [path] })}
      />
    </I18nextProvider>,
  );
}

const button = (name: string | RegExp) => screen.findByRole("button", { name });

it("leads through the four pages to equal counts", async () => {
  const backend = await LocalBackend.open(phone.store);
  await fillPhone(backend, { books: 6, picture: () => PICTURE });
  const year = new Date().getFullYear();
  await askerOf(server.backend.fetch)(
    "PUT",
    `/reading-goals/${year.toString()}`,
    { targetBooks: 12 },
  );
  await openApp("/with-a-server");
  await userEvent.click(
    await screen.findByRole("link", { name: "Copy my books" }),
  );

  expect(await button("Continue")).toBeDisabled();
  const address = screen.getByLabelText("Instance address");
  await userEvent.fill(address, "https://wrong.test");
  await userEvent.click(await button("Sign in"));
  expect(await screen.findByRole("alert")).toHaveTextContent(
    "There is no Legivum server at this address.",
  );
  await userEvent.fill(address, MOVE_ORIGIN);
  await userEvent.click(await button("Sign in"));
  await screen.findByText("Signed in to server.test as Deniz.");
  expect(await button("Continue")).toBeDisabled();
  await userEvent.click(await button("Save a backup"));
  await screen.findByText(/^The backup is ready/u);
  await userEvent.click(await button("Continue"));

  expect(await screen.findByRole("row", { name: "Books 6" })).toBeVisible();
  await screen.findByText(/Only you can see them/u);
  expect(await button("Start copying")).toBeDisabled();
  await userEvent.click(
    await screen.findByLabelText("The one on this phone: 24 books"),
  );
  await userEvent.click(await button("Start copying"));

  await screen.findByRole("heading", {
    name: "Everything is at the server",
    level: 1,
  });
  expect(screen.getByRole("row", { name: "Books 6 6" })).toBeVisible();
  expect(screen.getByRole("row", { name: "Photos 8 8" })).toBeVisible();
  expect(await button("Go on with the server")).toBeEnabled();
  expect(server.backend.data.goalOf(year)?.target).toBe(24);

  await userEvent.click(await button("Take back what is at the server"));
  const dialog = await screen.findByRole("dialog");
  await userEvent.click(
    within(dialog).getByRole("button", { name: "Take back" }),
  );
  await screen.findByText(
    "Taken back. The books on this phone are as they were.",
  );
  expect(server.backend.counts.books).toBe(0);
  expect(server.backend.data.goalOf(year)?.target).toBe(12);
  await vi.waitFor(() => {
    expect(phone.origin).toBeUndefined();
  });
});

it("says on every page that it copies, and goes on after a break", async () => {
  const backend = await LocalBackend.open(phone.store);
  await fillPhone(backend, { books: 6 });
  const { Mover } = await import("../local/move/mover");
  server.left = 30;
  const access = {
    origin: MOVE_ORIGIN,
    accountId: "01989d56-e1db-7d8f-8f38-000000000001",
    username: "Deniz",
    fetch: server.fetch,
  };
  const before = new Mover(backend, () => Promise.resolve(access));
  await before.start(access, {});
  await before.settled();
  before.close();

  // The app is opened again, still without a connection.
  phone.origin = MOVE_ORIGIN;
  phone.isSignedIn = true;
  server.left = 0;
  await openApp("/");
  await screen.findByText(/^Copying waits for the connection/u);
  server.left = Infinity;
  window.dispatchEvent(new Event("online"));
  await screen.findByText("Copying is done. See how it went.", undefined, {
    timeout: 10_000,
  });
  expect(server.backend.counts.books).toBe(6);
});

it("asks about the old copy only after its time", async () => {
  const backend = await LocalBackend.open(phone.store);
  await fillPhone(backend, { books: 2 });
  const { profile } = backend;
  if (profile === null) throw new Error("No profile.");
  const keep = (keepUntil: string) =>
    backend.data.save([
      backend.data.put("profile", {
        ...profile,
        moved: {
          at: "2026-12-01T10:00:00.000Z",
          keepUntil,
          instanceOrigin: MOVE_ORIGIN,
        },
      }),
    ]);
  phone.origin = MOVE_ORIGIN;
  phone.isSignedIn = true;
  await keep("2999-01-01T00:00:00.000Z");
  await openApp("/with-a-server");
  await button("Account");
  expect(screen.queryByText(/Should the old copy/u)).toBeNull();
  cleanup();

  await keep("2026-12-31T10:00:00.000Z");
  await openApp("/with-a-server");
  await screen.findByText(/Should the old copy on this phone \(2 books\) go/u);
  await userEvent.click(await button("Delete the old copy"));
  expect(await phone.store.load()).not.toEqual([]);
  await userEvent.click(await button("Delete"));
  await vi.waitFor(async () => {
    expect(await phone.store.load()).toEqual([]);
  });
});
