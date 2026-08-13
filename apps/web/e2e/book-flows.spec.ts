import { expect, test } from "./fixtures";

const libraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de7";

test("sign in, open a library, and keep books in all supported formats", async ({
  page,
  identity,
  libraries,
  books,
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
    page.getByRole("heading", { name: "The Republic" }),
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
