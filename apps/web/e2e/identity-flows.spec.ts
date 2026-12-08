import { expect, test } from "./fixtures";
import { signOut } from "./ui";

const setupToken = `v1.${"A".repeat(43)}`;

test("an unauthenticated visit is routed to sign in and can authenticate", async ({
  page,
  identity,
}) => {
  identity.me = "unauthenticated";
  identity.setupRequired = false;

  await page.goto("/");
  await expect(page).toHaveURL("/login");
  await expect(page.getByRole("heading", { name: "Sign in" })).toBeVisible();

  await page.getByLabel("Username").fill("FirstAdmin");
  await page.getByLabel("Password").fill("correct horse battery staple");
  await page.getByRole("button", { name: "Sign in" }).click();

  await expect(
    page.getByRole("heading", { name: /hello, FirstAdmin/i }),
  ).toBeVisible();
  await expect(page).toHaveURL("/");
});

test("a wrong password shows a uniform error", async ({ page, identity }) => {
  identity.me = "unauthenticated";
  identity.login = "invalid";

  await page.goto("/login");
  await page.getByLabel("Username").fill("FirstAdmin");
  await page.getByLabel("Password").fill("wrong-password");
  await page.getByRole("button", { name: "Sign in" }).click();

  await expect(page.getByRole("alert")).toHaveText(
    /username or password is incorrect/i,
  );
});

test("setup completes from a fragment token and the fragment is cleared", async ({
  page,
  identity,
}) => {
  identity.me = "unauthenticated";
  identity.setupRequired = true;

  await page.goto(`/setup#token=${setupToken}`);
  await expect(
    page.getByRole("heading", { name: "Create the first administrator" }),
  ).toBeVisible();
  // The one-time token is stripped from the address bar immediately.
  expect(new URL(page.url()).hash).toBe("");

  await page.getByLabel("Username").fill("FirstAdmin");
  await page
    .getByLabel("Password", { exact: true })
    .fill("correct horse battery staple");
  await page.getByLabel("Repeat password").fill("correct horse battery staple");
  await page.getByRole("button", { name: "Create administrator" }).click();

  await expect(
    page.getByRole("heading", { name: /hello, FirstAdmin/i }),
  ).toBeVisible();

  const storage = await page.evaluate(() => ({
    local: JSON.stringify(window.localStorage),
    session: JSON.stringify(window.sessionStorage),
  }));
  expect(storage.local).not.toContain(setupToken);
  expect(storage.session).not.toContain(setupToken);
});

test("an invalid setup link is reported without a form", async ({
  page,
  identity,
}) => {
  identity.me = "unauthenticated";
  identity.setupRequired = true;

  await page.goto("/setup");

  await expect(
    page.getByRole("heading", { name: "This setup link is not valid." }),
  ).toBeVisible();
  await expect(
    page.getByRole("button", { name: "Create administrator" }),
  ).toHaveCount(0);
});

test("the sign-in screen honors the dark color scheme", async ({
  page,
  identity,
}) => {
  identity.me = "unauthenticated";
  await page.emulateMedia({ colorScheme: "dark" });

  await page.goto("/login");
  await expect(page.getByRole("heading", { name: "Sign in" })).toBeVisible();

  const canvas = await page.evaluate(
    () => getComputedStyle(document.documentElement).backgroundColor,
  );
  expect(canvas).toBe("rgb(20, 25, 23)");
});

test("signing out revokes the session with the CSRF token", async ({
  page,
  identity,
}) => {
  await page.goto("/");
  await expect(
    page.getByRole("heading", { name: /hello, FirstAdmin/i }),
  ).toBeVisible();

  await signOut(page);

  await expect(page.getByRole("heading", { name: "Sign in" })).toBeVisible();
  expect(identity.logoutCsrf).toBe("csrf-token-value");
});
