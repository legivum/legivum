import { expect, test } from "./fixtures";
import {
  addManualBook,
  breadcrumb,
  closeDialog,
  createLibrary,
  openAddBook,
  openBookActions,
  openLibraries,
} from "./ui";

const libraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de7";

test("sign in, open a library, and keep books in all supported formats", async ({
  page,
  identity,
  libraries,
  books,
  catalog,
}) => {
  identity.me = "unauthenticated";
  libraries.items = [
    {
      id: libraryId,
      name: "Istanbul",
      description: "Books at the Istanbul home",
      role: "Owner",
      createdAt: "2026-08-11T15:30:00Z",
      joinedAt: "2026-08-11T15:30:00Z",
    },
  ];

  await page.goto("/");
  await page.getByLabel("Username").fill("FirstAdmin");
  await page.getByLabel("Password").fill("correct horse battery staple");
  await page.getByRole("button", { name: "Sign in" }).click();
  await openLibraries(page);
  await page.getByRole("link", { name: "Istanbul", exact: true }).click();

  await expect(page).toHaveURL(`/libraries/${libraryId}/books`);

  await addManualBook(page, {
    title: "The Republic",
    authors: "Plato",
    year: "1992",
    pages: "416",
    format: "Print",
  });
  await closeDialog(page);
  await expect(
    page.getByRole("heading", { name: "The Republic" }),
  ).toBeVisible();
  const republicCard = await openBookActions(page, "The Republic");
  await republicCard.getByRole("menuitem", { name: "Edit details" }).click();
  const editor = page.getByRole("dialog", { name: "Edit book details" });
  await expect(editor.getByLabel("Title", { exact: true })).toHaveValue(
    "The Republic",
  );
  await editor
    .getByLabel("Title", { exact: true })
    .fill("The Republic — Revised");
  await editor.getByRole("button", { name: "Save changes" }).click();
  await expect(page.getByText("Book details updated.")).toBeVisible();
  await editor.getByRole("button", { name: "Close" }).click();
  await expect(
    page.getByRole("heading", { name: "The Republic — Revised" }),
  ).toBeVisible();
  expect(catalog.metadataUpdates).toHaveLength(1);
  expect(catalog.metadataUpdates[0]).toMatchObject({
    libraryId,
    csrf: "csrf-token-value",
    body: { expectedRevision: 1, title: "The Republic — Revised" },
  });

  await addManualBook(page, {
    title: "Meditations",
    authors: "Marcus Aurelius",
    format: "E-book",
  });
  await addManualBook(page, {
    title: "The Odyssey",
    authors: "Homer",
    format: "Audiobook",
    medium: "Digital",
  });
  await closeDialog(page);
  await expect(
    page.getByRole("heading", { name: "Meditations" }),
  ).toBeVisible();
  await expect(
    page.getByRole("heading", { name: "The Odyssey" }),
  ).toBeVisible();

  expect(books.creates).toHaveLength(3);
  for (const creation of books.creates) {
    expect(creation.libraryId).toBe(libraryId);
    expect(creation.csrf).toBe("csrf-token-value");
    expect(creation.idempotencyKey).toMatch(
      /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i,
    );
  }
  expect(
    books.creates.map(({ body }) => [body.format, body.copyMedium]),
  ).toEqual([
    ["Print", "Physical"],
    ["EBook", "Digital"],
    ["Audiobook", "Digital"],
  ]);
  expect(books.creates.map(({ body }) => [body.title, body.authors])).toEqual([
    ["The Republic", ["Plato"]],
    ["Meditations", ["Marcus Aurelius"]],
    ["The Odyssey", ["Homer"]],
  ]);
  expect(
    new Set(books.creates.map(({ idempotencyKey }) => idempotencyKey)).size,
  ).toBe(3);

  identity.me = "authenticated";
  await page.reload();
  await expect(
    page.getByRole("heading", { name: "The Republic — Revised" }),
  ).toBeVisible();
  await expect(
    page.getByRole("heading", { name: "Meditations" }),
  ).toBeVisible();
  await expect(
    page.getByRole("heading", { name: "The Odyssey" }),
  ).toBeVisible();

  const hasHorizontalOverflow = await page.evaluate(
    () =>
      document.documentElement.scrollWidth >
      document.documentElement.clientWidth,
  );
  expect(hasHorizontalOverflow).toBe(false);
});

test("promote a local edition and reuse it as an independent copy elsewhere", async ({
  page,
  libraries,
  books,
  catalog,
}) => {
  await page.goto("/libraries");
  await createLibrary(page, "Istanbul");
  await expect(page.getByRole("heading", { name: "Istanbul" })).toBeVisible();

  await createLibrary(page, "Ankara");
  await expect(page.getByRole("heading", { name: "Ankara" })).toBeVisible();
  expect(libraries.items).toHaveLength(2);

  const [source, target] = libraries.items;

  await page.getByRole("link", { name: "Istanbul", exact: true }).click();
  await expect(page).toHaveURL(`/libraries/${source.id}/books`);
  await addManualBook(page, {
    title: "The Republic",
    authors: "Plato",
    format: "Print",
  });
  await closeDialog(page);

  const sourceCard = await openBookActions(page, "The Republic");
  await expect(
    sourceCard.getByText("Shared catalog", { exact: true }),
  ).toHaveCount(0);

  await sourceCard
    .getByRole("menuitem", { name: "Share with catalog" })
    .click();
  await expect(
    page.getByText("This edition is now in the shared catalog."),
  ).toBeVisible();
  await openBookActions(page, "The Republic");
  await expect(
    sourceCard.getByText("Shared catalog", { exact: true }),
  ).toBeVisible();
  await expect(
    sourceCard.getByRole("menuitem", { name: "Share with catalog" }),
  ).toHaveCount(0);
  await page.keyboard.press("Escape");
  expect(catalog.promotions).toHaveLength(1);
  expect(catalog.promotions[0].libraryId).toBe(source.id);
  expect(catalog.promotions[0].csrf).toBe("csrf-token-value");

  await breadcrumb(page, "Libraries").click();
  await page.getByRole("link", { name: "Ankara", exact: true }).click();
  await expect(page).toHaveURL(`/libraries/${target.id}/books`);
  await expect(
    page.getByRole("heading", { name: "No books here yet" }),
  ).toBeVisible();

  const shared = await openAddBook(page, "From the shared catalog");
  await shared.getByLabel("Search the shared catalog").fill("Republic");
  await shared.getByRole("button", { name: "Search" }).click();
  await shared.getByRole("radio", { name: /Plato · Print/ }).click();

  const medium = shared.getByLabel("Medium");
  await expect(medium).toBeDisabled();
  await expect(medium).toHaveValue("Physical");
  await shared.getByRole("button", { name: "Add copy" }).click();

  await expect(
    shared.getByText("Copy added from the shared catalog."),
  ).toBeVisible();
  await closeDialog(page);
  const targetCard = await openBookActions(page, "The Republic");
  await expect(
    targetCard.getByText("Shared catalog", { exact: true }),
  ).toBeVisible();
  await expect(
    targetCard.getByRole("menuitem", { name: "Share with catalog" }),
  ).toHaveCount(0);
  await page.keyboard.press("Escape");

  expect(catalog.searches).toEqual(["Republic"]);
  expect(catalog.reuses).toHaveLength(1);
  expect(catalog.reuses[0].libraryId).toBe(target.id);
  expect(catalog.reuses[0].csrf).toBe("csrf-token-value");
  expect(catalog.reuses[0].idempotencyKey).toMatch(
    /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i,
  );
  expect(catalog.reuses[0].body).toEqual({
    sharedEditionId: catalog.editions[0].sharedEditionId,
    copyMedium: "Physical",
    hideFromPublic: false,
  });

  // The two libraries hold separate copies of one shared edition.
  const sourceCopies = books.itemsByLibrary[source.id];
  const targetCopies = books.itemsByLibrary[target.id];
  expect(sourceCopies).toHaveLength(1);
  expect(targetCopies).toHaveLength(1);
  expect(sourceCopies[0].id).not.toBe(targetCopies[0].id);
  expect(sourceCopies[0].sharedEditionId).toBe(targetCopies[0].sharedEditionId);

  await breadcrumb(page, "Libraries").click();
  await page.getByRole("link", { name: "Istanbul", exact: true }).click();
  await expect(
    page.getByRole("article", { name: "The Republic" }),
  ).toBeVisible();
});

test("manage a copy location, metadata, and archive lifecycle", async ({
  page,
  libraries,
  books,
}) => {
  libraries.items = [
    {
      id: libraryId,
      name: "Adana",
      description: "Books at home",
      role: "Owner",
      createdAt: "2026-08-11T15:30:00Z",
      joinedAt: "2026-08-11T15:30:00Z",
    },
  ];
  const copy = {
    id: "01989d56-e1db-7d8f-8f38-4f4b5ec04dc1",
    catalogEntryId: "01989d56-e1db-7d8f-8f38-4f4b5ec04dc2",
    workId: "01989d56-e1db-7d8f-8f38-4f4b5ec04dc0",
    title: "The Republic",
    subtitle: null,
    isbn: null,
    format: "Print",
    medium: "Physical",
    scope: "Local",
    sharedEditionId: null,
    authors: ["Plato"],
    translators: [],
    state: "Active" as "Active" | "Archived",
    revision: 1,
    createdAt: "2026-08-13T13:30:00Z",
  };
  books.itemsByLibrary[libraryId] = [copy];
  const location = {
    id: "01989d56-e1db-7d8f-8f38-4f4b5ec04dc3",
    libraryId,
    parentLocationId: null,
    name: "Adana home",
    type: "Building",
    description: null,
    depth: 0,
    sortOrder: 0,
  };
  let detail = {
    ...copy,
    libraryId,
    location: null as null | {
      id: string;
      name: string;
      type: string | null;
      depth: number;
    },
    condition: null as string | null,
    acquiredOn: null as string | null,
    acquisitionSource: null as string | null,
    note: null as string | null,
    canEdit: true,
    updatedAt: copy.createdAt,
  };

  await page.route(`**/api/v1/libraries/${libraryId}/locations`, (route) =>
    route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify({ items: [location], isTruncated: false }),
    }),
  );
  await page.route(
    `**/api/v1/libraries/${libraryId}/copies/${copy.id}`,
    async (route) => {
      if (route.request().method() === "PUT") {
        const body = route.request().postDataJSON() as {
          condition: string | null;
          locationId: string | null;
        };
        detail = {
          ...detail,
          condition: body.condition,
          location:
            body.locationId === null
              ? null
              : {
                  id: location.id,
                  name: location.name,
                  type: location.type,
                  depth: 0,
                },
          revision: 2,
        };
      }
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify(detail),
      });
    },
  );
  await page.route(
    `**/api/v1/libraries/${libraryId}/copies/${copy.id}/archive`,
    async (route) => {
      detail = { ...detail, state: "Archived", revision: 3 };
      copy.state = "Archived";
      copy.revision = 3;
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify(detail),
      });
    },
  );

  await page.goto(`/libraries/${libraryId}/books`);
  await page
    .getByRole("article", { name: copy.title })
    .getByRole("link")
    .click();
  await expect(page).toHaveURL(`/libraries/${libraryId}/copies/${copy.id}`);
  await page.getByRole("button", { name: "Edit copy" }).click();
  await page.locator("#copy-location").selectOption(location.id);
  await page.getByLabel("Condition").selectOption("Very good");
  await page.getByRole("button", { name: "Save changes" }).click();
  await expect(page.getByText("Copy details saved.")).toBeVisible();
  await page.getByRole("button", { name: "Book actions" }).click();
  await page.getByRole("menuitem", { name: "Archive copy" }).click();
  await expect(page.getByText("Copy archived.")).toBeVisible();
  await breadcrumb(page, "Adana").click();
  await page.getByRole("button", { name: "Archived" }).click();
  await expect(page.getByRole("article", { name: copy.title })).toBeVisible();
});
