import {
  cleanup,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { HttpResponse, http } from "msw";
import { I18nextProvider } from "react-i18next";
import { createMemoryRouter, MemoryRouter, RouterProvider } from "react-router";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { userEvent } from "vitest/browser";

import { appRoutes } from "../../app/router";
import { AccountMenu } from "../../app/shell/AppShell";
import { OfflineDataContext } from "../../offline/offlineDataContext";
import {
  deletePartitions,
  partitionNames,
  seedPartition,
} from "../../offline/offlineSessionTestSupport";
import { createSessionRecords } from "../../offline/sessionHint";
import { createAppI18n } from "../../shared/i18n/i18n";
import { ToastProvider } from "../../shared/ui/toast";
import { apiWorker } from "../../test/mocks/apiWorker";
import {
  authenticatedMe,
  loginSucceeds,
  logoutSucceeds,
  mockAccount,
  setupStatus,
  unreachableMe,
} from "../../test/mocks/identityHandlers";
import { AuthContext, type AuthContextValue } from "./auth/authContext";

const scope = {
  accountId: mockAccount.accountId,
  instanceOrigin: window.location.origin,
};
const records = createSessionRecords(
  window.localStorage,
  window.location.origin,
);

// Files share one origin, and other suites leave their partitions behind.
beforeEach(deletePartitions);
afterEach(async () => {
  cleanup();
  await deletePartitions();
});

async function renderApplication(path = "/") {
  const i18n = await createAppI18n({ storage: window.localStorage });
  render(
    <I18nextProvider i18n={i18n}>
      <RouterProvider
        router={createMemoryRouter(appRoutes, { initialEntries: [path] })}
      />
    </I18nextProvider>,
  );
}

async function chooseFromAccountMenu(name: string) {
  await userEvent.click(await screen.findByRole("button", { name: "Account" }));
  await userEvent.click(screen.getByRole("menuitem", { name }));
}

/** The seeded change has not been sent, and the app says so first. */
async function signOutAnyway() {
  const dialog = await screen.findByRole("dialog", {
    name: "Some changes are not sent yet",
  });
  await userEvent.click(
    within(dialog).getByRole("button", { name: "Sign out" }),
  );
}

/** Counts library pulls; the feed itself stays unreachable. */
function countPulls() {
  const seen = { pulls: 0 };
  apiWorker.use(
    http.get("/api/v1/sync/libraries", () => {
      seen.pulls += 1;
      return HttpResponse.error();
    }),
    // Keeps the seeded progress unsent.
    http.put("/api/v1/sync/operations/:operationId/reading-progress", () =>
      HttpResponse.error(),
    ),
  );
  return seen;
}

describe("an offline launch", () => {
  it("shows the saved libraries and says so", async () => {
    await seedPartition(scope);
    records.writeHint({
      accountId: scope.accountId,
      username: "Reader",
      verifiedAt: 1,
    });
    const network = countPulls();
    apiWorker.use(
      unreachableMe(),
      http.get("/api/v1/libraries", () => HttpResponse.error()),
    );
    await renderApplication("/libraries");
    expect(
      await screen.findByText(/this is the copy saved on this device/i),
    ).toBeVisible();
    expect(
      await screen.findByRole("heading", { name: "Saved shelf" }),
    ).toBeVisible();
    expect(network.pulls).toBe(0);

    // Signing out offline needs no request at all.
    await chooseFromAccountMenu("Sign out");
    await signOutAnyway();
    expect(await screen.findByRole("alert")).toHaveTextContent(
      /signed out on this device/i,
    );
    expect(records.readHint()).toBeNull();
    expect(records.readPendingRevocation()).not.toBeNull();
    expect(await partitionNames()).toHaveLength(1);
  });
});

describe("the home screen", () => {
  it("links the saved libraries offline and catches up afterwards", async () => {
    await seedPartition(scope);
    records.writeHint({
      accountId: scope.accountId,
      username: "Reader",
      verifiedAt: 1,
    });
    countPulls();
    apiWorker.use(
      unreachableMe(),
      http.get("/api/v1/libraries", () => HttpResponse.error()),
      http.get("/api/v1/readings", () => HttpResponse.error()),
    );
    await renderApplication("/");
    expect(
      await screen.findByRole("link", { name: "Saved shelf" }),
    ).toHaveAttribute(
      "href",
      expect.stringMatching(/^\/libraries\/.+\/books$/u),
    );

    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
      http.get("/api/v1/readings", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
    );
    window.dispatchEvent(new Event("online"));
    expect(await screen.findByText("Nothing in progress")).toBeVisible();
    await waitFor(() => {
      expect(screen.queryByText("Saved shelf")).not.toBeInTheDocument();
    });
  });

  it("still asks for a connection when nothing is saved", async () => {
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/sync/libraries", () => HttpResponse.error()),
      http.get("/api/v1/libraries", () => HttpResponse.error()),
      http.get("/api/v1/readings", () => HttpResponse.error()),
    );
    await renderApplication("/");
    expect(
      await screen.findByText(
        "Check your connection and try loading the list again.",
      ),
    ).toBeVisible();
  });
});

describe("a confirmed session", () => {
  it("continues the saved copy when the same reader signs in again", async () => {
    await seedPartition(scope);
    const cursors: (string | null)[] = [];
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries", () => HttpResponse.error()),
      http.put("/api/v1/sync/operations/:operationId/reading-progress", () =>
        HttpResponse.error(),
      ),
      http.get("/api/v1/sync/libraries", ({ request }) => {
        cursors.push(new URL(request.url).searchParams.get("cursor"));
        return HttpResponse.error();
      }),
      logoutSucceeds(),
      loginSucceeds(),
      setupStatus(false),
    );
    await renderApplication("/libraries");
    await waitFor(() => {
      expect(cursors.length).toBeGreaterThan(0);
    });
    await chooseFromAccountMenu("Sign out");
    await signOutAnyway();
    await userEvent.fill(
      await screen.findByLabelText("Username"),
      "FirstAdmin",
    );
    await userEvent.fill(screen.getByLabelText("Password"), "a password");
    cursors.length = 0;
    await userEvent.click(screen.getByRole("button", { name: "Sign in" }));
    await waitFor(() => {
      expect(cursors.length).toBeGreaterThan(0);
    });
    // No new baseline, and the unsent change is still there.
    expect(new Set(cursors)).toEqual(new Set(["seed_changes"]));
    await chooseFromAccountMenu("Delete my data on this device");
    expect(
      await screen.findByText(/1 change hasn't been sent to the server/i),
    ).toBeInTheDocument();
  });

  it("closes the previous reader's copy when the account changed", async () => {
    await seedPartition(scope);
    records.writeHint({
      accountId: scope.accountId,
      username: "Reader",
      verifiedAt: 1,
    });
    countPulls();
    apiWorker.use(
      unreachableMe(),
      http.get("/api/v1/libraries", () => HttpResponse.error()),
    );
    await renderApplication("/libraries");
    expect(
      await screen.findByRole("heading", { name: "Saved shelf" }),
    ).toBeVisible();
    apiWorker.use(
      authenticatedMe({
        accountId: "00000000-0000-0000-0000-0000000000b2" as never,
        username: "SecondReader" as never,
      }),
      http.get("/api/v1/libraries", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
    );
    window.dispatchEvent(new Event("online"));
    expect(
      await screen.findByText("You're now signed in as SecondReader."),
    ).toBeVisible();
    await waitFor(() => {
      expect(screen.queryByText("Saved shelf")).not.toBeInTheDocument();
    });
  });
});

describe("deleting local data", () => {
  it("says that the data is still there when an offline deletion fails", async () => {
    await seedPartition(scope);
    records.writeHint({
      accountId: scope.accountId,
      username: "Reader",
      verifiedAt: 1,
    });
    apiWorker.use(
      unreachableMe(),
      http.get("/api/v1/libraries", () => HttpResponse.error()),
    );
    await renderApplication("/libraries");
    await screen.findByRole("heading", { name: "Saved shelf" });
    await chooseFromAccountMenu("Delete my data on this device");
    const remove = vi
      .spyOn(IDBFactory.prototype, "deleteDatabase")
      .mockImplementation(() => {
        throw new Error("The disk is gone.");
      });
    await userEvent.click(
      await screen.findByRole("button", { name: "Delete data" }),
    );
    expect(
      await screen.findByText(
        /couldn't be deleted and is still on this device/i,
      ),
    ).toBeVisible();
    remove.mockRestore();
    expect(await partitionNames()).toHaveLength(1);
  });

  it("says what deleting means without a connection, and that it worked", async () => {
    await seedPartition(scope);
    records.writeHint({
      accountId: scope.accountId,
      username: "Reader",
      verifiedAt: 1,
    });
    apiWorker.use(
      unreachableMe(),
      http.get("/api/v1/libraries", () => HttpResponse.error()),
    );
    await renderApplication("/libraries");
    await screen.findByRole("heading", { name: "Saved shelf" });
    await chooseFromAccountMenu("Delete my data on this device");
    await waitFor(() => {
      expect(
        screen.getByText(
          /can't use Legivum here until the connection is back/i,
        ),
      ).toBeVisible();
    });
    expect(screen.queryByText(/you stay signed in/i)).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Delete data" }));
    expect(
      await screen.findByText("Your data on this device was deleted."),
    ).toBeVisible();
    expect(await partitionNames()).toEqual([]);
  });

  it("asks first, deletes, and stays empty until the next sign-in", async () => {
    await seedPartition(scope);
    const network = countPulls();
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/libraries", () =>
        HttpResponse.json({ items: [], nextCursor: null }),
      ),
    );
    await renderApplication("/libraries");
    await waitFor(() => {
      expect(network.pulls).toBeGreaterThan(0);
    });
    await chooseFromAccountMenu("Delete my data on this device");
    // The text exists a moment before the dialog is shown.
    await waitFor(() => {
      expect(
        screen.getByText(/1 change hasn't been sent to the server/i),
      ).toBeVisible();
    });
    await userEvent.click(screen.getByRole("button", { name: "Cancel" }));
    expect(await partitionNames()).toHaveLength(1);

    await chooseFromAccountMenu("Delete my data on this device");
    await userEvent.click(
      await screen.findByRole("button", { name: "Delete data" }),
    );
    expect(
      await screen.findByText(/works again after you sign in again/i),
    ).toBeVisible();
    expect(await partitionNames()).toEqual([]);
    expect(records.readHint()).toBeNull();

    // A reload keeps the choice: no download, no partition, no hint.
    cleanup();
    network.pulls = 0;
    await renderApplication("/libraries");
    expect(
      await screen.findByText(/works again after you sign in again/i),
    ).toBeVisible();
    await userEvent.click(screen.getByRole("button", { name: "Account" }));
    expect(
      screen.getByRole("menuitem", { name: "Delete my data on this device" }),
    ).toBeDisabled();
    await userEvent.keyboard("{Escape}");
    expect(network.pulls).toBe(0);
    expect(await partitionNames()).toEqual([]);
    expect(records.readHint()).toBeNull();

    // Signing out and in again starts a fresh copy.
    apiWorker.use(logoutSucceeds(), setupStatus(false), loginSucceeds());
    const [bannerSignOut] = screen.getAllByRole("button", { name: "Sign out" });
    if (bannerSignOut === undefined) throw new Error("No sign-out button.");
    await userEvent.click(bannerSignOut);
    await userEvent.fill(
      await screen.findByLabelText("Username"),
      "FirstAdmin",
    );
    await userEvent.fill(screen.getByLabelText("Password"), "a password");
    await userEvent.click(screen.getByRole("button", { name: "Sign in" }));
    await waitFor(async () => {
      expect(await partitionNames()).toHaveLength(1);
      expect(network.pulls).toBeGreaterThan(0);
    });
    expect(records.readErased()).toBeNull();
  });

  it.each([
    ["web", 1],
    ["native", 0],
  ] as const)("is offered in the %s app: %i", async (mode, count) => {
    const i18n = await createAppI18n({ storage: window.localStorage });
    render(
      <I18nextProvider i18n={i18n}>
        <MemoryRouter>
          <AuthContext
            value={
              {
                mode,
                status: "authenticated",
                account: { ...mockAccount },
              } as unknown as AuthContextValue
            }
          >
            <OfflineDataContext value={{ status: "opening", store: null }}>
              <ToastProvider>
                <AccountMenu />
              </ToastProvider>
            </OfflineDataContext>
          </AuthContext>
        </MemoryRouter>
      </I18nextProvider>,
    );
    await userEvent.click(screen.getByRole("button", { name: "Account" }));
    expect(screen.getByRole("menuitem", { name: "Sign out" })).toBeVisible();
    expect(
      screen.queryAllByRole("menuitem", {
        name: "Delete my data on this device",
      }),
    ).toHaveLength(count);
  });
});
