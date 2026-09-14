import { expect, test } from "./fixtures";

test("signed-in shell starts in English without horizontal overflow", async ({
  page,
}) => {
  await page.goto("/");

  await expect(
    page.getByRole("heading", { name: /keep the books/i }),
  ).toBeVisible();
  const skipLink = page.getByRole("link", { name: "Skip to content" });
  await skipLink.focus();
  await expect(skipLink).toBeVisible();
  await expect(page.locator("html")).toHaveAttribute("lang", "en");

  const hasHorizontalOverflow = await page.evaluate(
    () =>
      document.documentElement.scrollWidth >
      document.documentElement.clientWidth,
  );
  expect(hasHorizontalOverflow).toBe(false);
});

test("selected language persists across a reload", async ({ page }) => {
  await page.goto("/");

  await page.getByRole("combobox", { name: "Language" }).selectOption("tr");
  await expect(
    page.getByRole("heading", { name: /kitapları sakla/i }),
  ).toBeVisible();

  await page.reload();

  await expect(
    page.getByRole("heading", { name: /kitapları sakla/i }),
  ).toBeVisible();
  await expect(page.locator("html")).toHaveAttribute("lang", "tr");
});

test("unknown English route returns to the home route", async ({ page }) => {
  await page.goto("/missing-page");

  await expect(
    page.getByRole("heading", { name: "This page is not on the shelf." }),
  ).toBeVisible();
  await page.getByRole("link", { name: "Return home" }).click();

  await expect(page).toHaveURL("/");
  await expect(
    page.getByRole("heading", { name: /keep the books/i }),
  ).toBeVisible();
});

test("browser journeys cannot contact an external origin", async ({ page }) => {
  await page.goto("/");

  const outcome = await page.evaluate(async () => {
    try {
      await fetch("https://unhandled.legivum.invalid/resource");
      return "resolved";
    } catch {
      return "blocked";
    }
  });

  expect(outcome).toBe("blocked");
});
