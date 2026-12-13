import { expect, type Locator, type Page } from "@playwright/test";

// Shared journeys through the application's navigation, menus and dialogs, so
// each spec describes what the reader does rather than where controls sit.

export async function openLibraries(page: Page): Promise<void> {
  await page
    .getByRole("navigation", { name: "Main" })
    .getByRole("link", { name: "Libraries", exact: true })
    .click();
  // The home screen lists the same libraries as shortcuts; wait for the
  // libraries page so a following click cannot land on the page being left.
  await expect(page).toHaveURL(/\/libraries$/u);
}

export async function goHome(page: Page): Promise<void> {
  await page.getByRole("link", { name: "Legivum", exact: true }).click();
}

export function breadcrumb(page: Page, name: string): Locator {
  return page
    .getByRole("navigation", { name: "Breadcrumb" })
    .getByRole("link", { name, exact: true });
}

export async function createLibrary(
  page: Page,
  name: string,
  description?: string,
): Promise<void> {
  await page.getByRole("button", { name: "New library" }).first().click();
  const dialog = page.getByRole("dialog", { name: "Create a library" });
  await dialog.getByLabel("Library name").fill(name);
  if (description !== undefined) {
    await dialog.getByLabel("Description (optional)").fill(description);
  }
  await dialog.getByRole("button", { name: "Create library" }).click();
  await expect(dialog).toBeHidden();
}

export async function openAddBook(
  page: Page,
  choice = "Type the details",
): Promise<Locator> {
  await page.getByRole("button", { name: "Add book", exact: true }).click();
  await page.getByRole("menuitem", { name: choice }).click();
  const dialog = page.getByRole("dialog");
  await expect(dialog).toBeVisible();
  return dialog;
}

export type ManualBook = Readonly<{
  title: string;
  authors?: string;
  year?: string;
  pages?: string;
  format?: "Print" | "E-book" | "Audiobook";
  medium?: "Physical" | "Digital";
}>;

// Adds one book through the manual dialog and leaves the dialog open, as a
// reader entering several books in a row would.
export async function addManualBook(page: Page, book: ManualBook) {
  let dialog = page.getByRole("dialog", { name: "Add a book" });
  if (!(await dialog.isVisible())) {
    dialog = await openAddBook(page);
  }
  await dialog.getByLabel("Title", { exact: true }).fill(book.title);
  if (book.authors !== undefined) {
    await dialog.getByLabel("Authors (optional)").fill(book.authors);
  }
  if (book.year !== undefined) {
    await dialog.getByLabel("Publication year (optional)").fill(book.year);
  }
  if (book.pages !== undefined) {
    await dialog.getByLabel("Page count (optional)").fill(book.pages);
  }
  if (book.format !== undefined) {
    await dialog
      .getByLabel("Format", { exact: true })
      .selectOption({ label: book.format });
  }
  if (book.medium !== undefined) {
    await dialog
      .getByLabel("Medium", { exact: true })
      .selectOption({ label: book.medium });
  }
  await dialog.getByRole("button", { name: "Add book", exact: true }).click();
  await expect(dialog.getByLabel("Title", { exact: true })).toHaveValue("");
}

export async function closeDialog(page: Page): Promise<void> {
  const dialog = page.getByRole("dialog");
  await dialog.getByRole("button", { name: "Close" }).click();
  await expect(dialog).toBeHidden();
}

export async function openBookActions(
  page: Page,
  title: string,
): Promise<Locator> {
  const card = page.getByRole("article", { name: title });
  await card.getByRole("button", { name: /^Actions for / }).click();
  return card;
}

export async function signOut(page: Page): Promise<void> {
  await page.getByRole("button", { name: "Account" }).click();
  await page.getByRole("menuitem", { name: "Sign out" }).click();
}

export async function chooseLanguage(
  page: Page,
  language: "English" | "Türkçe",
  accountLabel = "Account",
): Promise<void> {
  await page.getByRole("button", { name: accountLabel }).click();
  await page.getByRole("menuitem", { name: language }).click();
}

// Desktop readers search from the bar; on narrow screens the Search tab opens
// the search page.
export async function searchBooks(page: Page, query: string): Promise<void> {
  const bar = page.getByRole("search").getByRole("searchbox");
  const link = page
    .getByRole("navigation", { name: "Main" })
    .getByRole("link", { name: "Search", exact: true });
  // Wide screens search from the header, narrow ones from the tab bar; wait
  // for the signed-in shell to show one of them before choosing.
  await expect(bar.or(link).first()).toBeVisible();
  if (await bar.isVisible()) {
    await bar.fill(query);
    await bar.press("Enter");
    return;
  }
  await link.click();
  await page.getByLabel("Search books").fill(query);
  await page.getByRole("button", { name: "Search", exact: true }).click();
}
