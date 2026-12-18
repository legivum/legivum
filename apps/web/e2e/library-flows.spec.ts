import { expect, test } from "./fixtures";
import { createLibrary, goHome, openLibraries } from "./ui";

test("sign in, create a library, and keep it after navigation", async ({
  page,
  identity,
  libraries,
}) => {
  identity.me = "unauthenticated";
  identity.setupRequired = false;

  await page.goto("/");
  await page.getByLabel("Username").fill("FirstAdmin");
  await page.getByLabel("Password").fill("correct horse battery staple");
  await page.getByRole("button", { name: "Sign in" }).click();
  await openLibraries(page);

  await expect(page).toHaveURL("/libraries");
  await expect(
    page.getByRole("heading", { name: "No libraries yet" }),
  ).toBeVisible();

  await createLibrary(page, "Istanbul", "Books at the Istanbul home");

  await expect(page.getByRole("heading", { name: "Istanbul" })).toBeVisible();
  expect(libraries.createCsrf).toBe("csrf-token-value");
  expect(libraries.createIdempotencyKey).toMatch(
    /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i,
  );

  await goHome(page);
  await openLibraries(page);
  await expect(page.getByRole("heading", { name: "Istanbul" })).toBeVisible();

  const hasHorizontalOverflow = await page.evaluate(
    () =>
      document.documentElement.scrollWidth >
      document.documentElement.clientWidth,
  );
  expect(hasHorizontalOverflow).toBe(false);
});
