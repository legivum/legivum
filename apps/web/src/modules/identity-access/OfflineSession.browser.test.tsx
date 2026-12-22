import { cleanup, render, screen, waitFor } from "@testing-library/react";
import { HttpResponse, http } from "msw";
import { I18nextProvider } from "react-i18next";
import { createMemoryRouter, MemoryRouter, RouterProvider } from "react-router";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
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
    expect(await screen.findByRole("alert")).toHaveTextContent(
      /signed out on this device/i,
    );
    expect(records.readHint()).toBeNull();
    expect(records.readPendingRevocation()).not.toBeNull();
    expect(await partitionNames()).toHaveLength(1);
  });
});

describe("deleting local data", () => {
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
    expect(
      await screen.findByText(/1 change hasn't been sent to the server/i),
    ).toBeVisible();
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
