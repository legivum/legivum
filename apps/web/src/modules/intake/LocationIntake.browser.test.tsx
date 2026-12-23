import {
  cleanup,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { userEvent } from "vitest/browser";
import { I18nextProvider } from "react-i18next";
import { MemoryRouter } from "react-router";
import { StrictMode } from "react";
import { HttpResponse, http } from "msw";

import type { IntakeDraftV1, LocalDataStore } from "../../offline";
import { OfflineDataContext } from "../../offline/offlineDataContext";
import { createLegivumApiClient } from "../../shared/api/apiClient";
import { createAppI18n } from "../../shared/i18n/i18n";
import { apiWorker } from "../../test/mocks/apiWorker";
import { ScopedAuthenticatedBookIntake } from "./routes/BookIntakeRoute";

const libraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de7";
const shelfId = "01989d56-e1db-7d8f-8f38-4f4b5ec04dfb";

function locationRow(
  id: string,
  name: string,
  parentLocationId: string | null,
  depth: number,
) {
  return {
    id,
    libraryId,
    parentLocationId,
    name,
    type: null,
    description: null,
    depth,
    sortOrder: 0,
  };
}

afterEach(() => {
  cleanup();
});

describe("intake default location", () => {
  it("shows hierarchical paths and a No location default option", async () => {
    apiWorker.use(
      http.get("/api/v1/libraries/:libraryId/locations", () =>
        HttpResponse.json({
          items: [
            locationRow("a", "Home", null, 0),
            locationRow("b", "Study", "a", 1),
            locationRow(shelfId, "Shelf 3", "b", 2),
          ],
          isTruncated: false,
        }),
      ),
    );
    await renderIntake(intakeStore());
    const select = await screen.findByLabelText("Default location");
    expect(
      within(select).getByRole("option", { name: "No location" }),
    ).toBeVisible();
    await waitFor(() => {
      expect(
        within(select).getByRole("option", { name: "Home / Study / Shelf 3" }),
      ).toBeVisible();
    });
  });

  it("reports a truncated location list", async () => {
    apiWorker.use(
      http.get("/api/v1/libraries/:libraryId/locations", () =>
        HttpResponse.json({
          items: [locationRow(shelfId, "Shelf 3", null, 0)],
          isTruncated: true,
        }),
      ),
    );
    await renderIntake(intakeStore());
    expect(
      await defaults().findByText(
        "Showing the first locations only. Some are not listed here.",
      ),
    ).toBeVisible();
  });

  it("disables and explains the location control for a digital default", async () => {
    apiWorker.use(
      http.get("/api/v1/libraries/:libraryId/locations", () =>
        HttpResponse.json({
          items: [locationRow(shelfId, "Shelf 3", null, 0)],
          isTruncated: false,
        }),
      ),
    );
    await renderIntake(intakeStore());
    const medium = await screen.findByLabelText("Default medium");
    await userEvent.selectOptions(medium, "Digital");
    const select = await screen.findByLabelText("Default location");
    expect(select).toBeDisabled();
    expect(
      screen.getByText(
        "Digital copies are not shelved, so no location is applied.",
      ),
    ).toBeVisible();
  });

  it("creates a location inline, auto-selects it, and applies it to a new draft", async () => {
    let created = false;
    const saved: IntakeDraftV1[] = [];
    apiWorker.use(
      http.get("/api/v1/libraries/:libraryId/locations", () =>
        HttpResponse.json({ items: [], isTruncated: false }),
      ),
      http.post("/api/v1/libraries/:libraryId/locations", () => {
        created = true;
        return HttpResponse.json(locationRow(shelfId, "Shelf 3", null, 0), {
          status: 201,
        });
      }),
    );
    await renderIntake(
      intakeStore({
        putIntakeDraft: (draft) => {
          saved.push(draft);
          return Promise.resolve();
        },
      }),
    );
    await userEvent.click(
      await screen.findByRole("button", { name: "Create a location" }),
    );
    await userEvent.type(screen.getByLabelText("Location name"), "Shelf 3");
    await userEvent.click(
      screen.getByRole("button", { name: "Create location" }),
    );
    await waitFor(() => {
      expect(created).toBe(true);
    });
    const select =
      await screen.findByLabelText<HTMLSelectElement>("Default location");
    await waitFor(() => {
      expect(select.value).toBe(shelfId);
    });

    await userEvent.click(screen.getByRole("tab", { name: "Type it" }));
    await userEvent.type(screen.getByLabelText("Title"), "Placed manual book");
    await userEvent.click(
      screen.getByRole("button", { name: "Add to review" }),
    );
    await waitFor(() => {
      expect(saved).toHaveLength(1);
    });
    expect(saved[0]?.book.locationId).toBe(shelfId);
  });

  it("surfaces a forbidden location list state", async () => {
    apiWorker.use(
      http.get("/api/v1/libraries/:libraryId/locations", () =>
        HttpResponse.json({ code: "x" }, { status: 401 }),
      ),
    );
    await renderIntake(intakeStore());
    expect(
      await defaults().findByText("Sign in again to load locations."),
    ).toBeVisible();
  });
});

// The same choice is offered with each book's details.
function defaults() {
  return within(
    screen.getByRole("region", { name: "Defaults for new drafts" }),
  );
}

async function renderIntake(store: LocalDataStore) {
  const i18n = await createAppI18n({ storage: window.localStorage });
  const client = createLegivumApiClient({ baseUrl: window.location.origin });
  render(
    <StrictMode>
      <I18nextProvider i18n={i18n}>
        <MemoryRouter>
          <OfflineDataContext value={{ status: "ready", store }}>
            <ScopedAuthenticatedBookIntake
              client={client}
              libraryId={libraryId}
            />
          </OfflineDataContext>
        </MemoryRouter>
      </I18nextProvider>
    </StrictMode>,
  );
}

function intakeStore(
  overrides: Partial<
    Pick<LocalDataStore, "listIntakeDrafts" | "putIntakeDraft">
  > = {},
): LocalDataStore {
  return {
    listIntakeDrafts: () => Promise.resolve([]),
    putIntakeDraft: () => Promise.resolve(),
    removeIntakeDraft: () => Promise.resolve(true),
    ...overrides,
  } as unknown as LocalDataStore;
}
