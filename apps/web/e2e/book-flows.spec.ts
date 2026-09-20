import { expect, test } from "./fixtures";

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
  await page.getByRole("link", { name: "Open libraries" }).click();
  await page.getByRole("link", { name: "Open Istanbul" }).click();

  await expect(page).toHaveURL(`/libraries/${libraryId}/books`);

  await page.getByLabel("Title", { exact: true }).fill("The Republic");
  await page.getByLabel("Authors (optional)").fill("Plato");
  await page.getByLabel("Publication year (optional)").fill("1992");
  await page.getByLabel("Page count (optional)").fill("416");
  await page.getByLabel("Format").selectOption({ label: "Print" });
  await page.getByRole("button", { name: "Add book" }).click();
  await expect(
    page.getByRole("heading", { name: "The Republic" }),
  ).toBeVisible();
  const republicCard = page.getByRole("article", { name: "The Republic" });
  await republicCard.getByRole("button", { name: "Edit details" }).click();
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

  await page.getByLabel("Title", { exact: true }).fill("Meditations");
  await page.getByLabel("Authors (optional)").fill("Marcus Aurelius");
  await page.getByLabel("Format").selectOption({ label: "E-book" });
  await page.getByRole("button", { name: "Add book" }).click();
  await expect(
    page.getByRole("heading", { name: "Meditations" }),
  ).toBeVisible();

  await page.getByLabel("Title", { exact: true }).fill("The Odyssey");
  await page.getByLabel("Authors (optional)").fill("Homer");
  await page.getByLabel("Format").selectOption({ label: "Audiobook" });
  await page.getByLabel("Medium").selectOption({ label: "Digital" });
  await page.getByRole("button", { name: "Add book" }).click();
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
  await page.getByLabel("Library name").fill("Istanbul");
  await page.getByRole("button", { name: "Create library" }).click();
  await expect(page.getByRole("heading", { name: "Istanbul" })).toBeVisible();

  await page.getByLabel("Library name").fill("Ankara");
  await page.getByRole("button", { name: "Create library" }).click();
  await expect(page.getByRole("heading", { name: "Ankara" })).toBeVisible();
  await expect(
    page.getByRole("button", { name: "Create library" }),
  ).toBeEnabled();
  expect(libraries.items).toHaveLength(2);

  const [source, target] = libraries.items;

  await page.getByRole("link", { name: "Open Istanbul" }).click();
  await expect(page).toHaveURL(`/libraries/${source.id}/books`);
  await page.getByLabel("Title", { exact: true }).fill("The Republic");
  await page.getByLabel("Authors (optional)").fill("Plato");
  await page.getByLabel("Format").selectOption({ label: "Print" });
  await page.getByRole("button", { name: "Add book" }).click();

  const sourceCard = page.getByRole("article", { name: "The Republic" });
  await expect(sourceCard).toBeVisible();
  await expect(
    sourceCard.getByText("Shared catalog", { exact: true }),
  ).toHaveCount(0);

  await sourceCard.getByRole("button", { name: "Share with catalog" }).click();
  await expect(
    page.getByText("This edition is now in the shared catalog."),
  ).toBeVisible();
  await expect(
    sourceCard.getByText("Shared catalog", { exact: true }),
  ).toBeVisible();
  await expect(
    sourceCard.getByRole("button", { name: "Share with catalog" }),
  ).toBeDisabled();
  expect(catalog.promotions).toHaveLength(1);
  expect(catalog.promotions[0].libraryId).toBe(source.id);
  expect(catalog.promotions[0].csrf).toBe("csrf-token-value");

  await page.getByRole("link", { name: "Back to libraries" }).click();
  await page.getByRole("link", { name: "Open Ankara" }).click();
  await expect(page).toHaveURL(`/libraries/${target.id}/books`);
  await expect(
    page.getByRole("heading", { name: "No books here yet" }),
  ).toBeVisible();

  await page.getByRole("radio", { name: "Use shared catalog" }).click();
  await page.getByLabel("Search the shared catalog").fill("Republic");
  await page.getByRole("button", { name: "Search" }).click();
  await page.getByRole("radio", { name: /Plato · Print/ }).click();

  const medium = page.getByLabel("Medium");
  await expect(medium).toBeDisabled();
  await expect(medium).toHaveValue("Physical");
  await page.getByRole("button", { name: "Add copy" }).click();

  await expect(
    page.getByText("Copy added from the shared catalog."),
  ).toBeVisible();
  const targetCard = page.getByRole("article", { name: "The Republic" });
  await expect(targetCard).toBeVisible();
  await expect(
    targetCard.getByText("Shared catalog", { exact: true }),
  ).toBeVisible();
  await expect(
    targetCard.getByRole("button", { name: "Share with catalog" }),
  ).toHaveCount(0);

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

  await page.getByRole("link", { name: "Back to libraries" }).click();
  await page.getByRole("link", { name: "Open Istanbul" }).click();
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
  await page.getByRole("link", { name: "Manage copy" }).click();
  await expect(page).toHaveURL(`/libraries/${libraryId}/copies/${copy.id}`);
  await page.locator("#copy-location").selectOption(location.id);
  await page.getByLabel("Condition").fill("Very good");
  await page.getByRole("button", { name: "Save changes" }).click();
  await expect(page.getByText("Copy details saved.")).toBeVisible();
  await page.getByRole("button", { name: "Archive copy" }).click();
  await expect(page.getByText("Copy archived.")).toBeVisible();
  await page.getByRole("link", { name: "Back to books" }).click();
  await page.getByRole("button", { name: "Archived" }).click();
  await expect(page.getByRole("article", { name: copy.title })).toBeVisible();
});
