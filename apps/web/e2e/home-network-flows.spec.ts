import { expect, test } from "./fixtures";

// The other journeys prove little here if the browser trusts the address.
test("a home address without encryption says so and stays usable", async ({
  page,
  identity,
  baseURL,
}) => {
  test.skip(baseURL?.includes("casaos.local") !== true);
  identity.me = "unauthenticated";
  await page.goto("/login");
  expect(
    await page.evaluate(() => [
      window.isSecureContext,
      "randomUUID" in crypto,
      "clipboard" in navigator,
    ]),
  ).toEqual([false, false, false]);
  await expect(page.getByText(/This address is not encrypted/)).toBeVisible();
  await expect(page.getByRole("button", { name: "Sign in" })).toBeEnabled();
});
