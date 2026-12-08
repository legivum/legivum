#!/usr/bin/env node
// Drive a running Legivum review stack like a user and capture screenshots.
//
// node walk.mjs --out DIR [--base URL] [--setup-url URL] [--full]
//               [--user NAME] [--password PASS] [--only name,name]
//
// First run: pass --setup-url (from `review-stack.sh setup-link`) to create the
// administrator. Later runs sign in with the same credentials. The script
// creates a "Review library" and seeds realistic books when it has fewer than
// eight, then captures each screen. It prints one line per screenshot and
// exits non-zero when any step failed. Failures are screenshotted as *-FAIL.png.
import { createRequire } from "node:module";
import { execFileSync } from "node:child_process";
import { mkdirSync, writeFileSync } from "node:fs";
import { join } from "node:path";

const args = parseArgs(process.argv.slice(2));
const root = execFileSync(
  "git",
  ["-C", import.meta.dirname, "rev-parse", "--show-toplevel"],
  { encoding: "utf8" },
).trim();
const require = createRequire(join(root, "apps/web/package.json"));
const { chromium } = require("@playwright/test");

const base = args.base ?? "http://127.0.0.1:8091";
const out = args.out ?? fail("--out DIR is required");
const user = args.user ?? "reviewer";
const password = args.password ?? "review-password-123";
const libraryName = "Review library";
const only = args.only ? new Set(args.only.split(",")) : null;
mkdirSync(out, { recursive: true });

// Realistic data: long titles, Turkish diacritics (including capital İ),
// translators, every format, with and without ISBN.
const books = [
  {
    title: "A History of Philosophy, Volume I: Greece and Rome",
    author: "Frederick Copleston",
    isbn: "9780385468435",
    year: "1993",
    format: "Print",
  },
  {
    title: "Meditations",
    author: "Marcus Aurelius",
    translator: "Gregory Hays",
    isbn: "9780812968255",
    year: "2002",
    format: "Print",
  },
  {
    title: "The Odyssey",
    author: "Homer",
    translator: "Emily Wilson",
    year: "2018",
    format: "Audiobook",
    medium: "Digital",
  },
  {
    title: "Kürk Mantolu Madonna",
    author: "Sabahattin Ali",
    isbn: "9789753638029",
    year: "1943",
    format: "Print",
  },
  {
    title: "Tutunamayanlar",
    author: "Oğuz Atay",
    year: "1972",
    format: "Print",
  },
  {
    title: "The Left Hand of Darkness",
    author: "Ursula K. Le Guin",
    year: "1969",
    format: "EBook",
  },
  { title: "İnce Memed", author: "Yaşar Kemal", year: "1955", format: "Print" },
  {
    title: "Gödel, Escher, Bach: An Eternal Golden Braid",
    author: "Douglas R. Hofstadter",
    isbn: "9780465026562",
    year: "1979",
    format: "Print",
  },
];

const browser = await chromium.launch();
const results = [];
const settle = async (page) => {
  await page.waitForLoadState("networkidle");
  await page.waitForTimeout(800);
};

async function context({
  width,
  height,
  scheme = "light",
  lang = "en",
  state,
}) {
  const ctx = await browser.newContext({
    viewport: { width, height },
    colorScheme: scheme,
    locale: lang === "tr" ? "tr-TR" : "en-US",
    isMobile: width < 600,
    hasTouch: width < 600,
    ...(state ? { storageState: state } : {}),
  });
  await ctx.addInitScript(
    (l) => window.localStorage.setItem("legivum.language", l),
    lang,
  );
  return ctx;
}

async function shot(page, name, action) {
  if (only && ![...only].some((screen) => name.endsWith(`-${screen}`))) return;
  try {
    await action();
    await settle(page);
    await page.screenshot({ path: join(out, `${name}.png`), fullPage: true });
    // A page wider than the viewport scrolls sideways on phones.
    const [scrollWidth, clientWidth] = await page.evaluate(() => [
      document.documentElement.scrollWidth,
      document.documentElement.clientWidth,
    ]);
    if (scrollWidth > clientWidth) {
      throw new Error(
        `horizontal overflow: ${String(scrollWidth)}px content in a ${String(clientWidth)}px viewport`,
      );
    }
    results.push({ name, ok: true });
    console.log("ok  ", name);
  } catch (error) {
    results.push({
      name,
      ok: false,
      error: String(error.message).split("\n")[0],
    });
    console.log("FAIL", name, results.at(-1).error);
    await page
      .screenshot({ path: join(out, `${name}-FAIL.png`), fullPage: true })
      .catch(() => {});
  }
}

// 1. Account and data, in English so labels are predictable.
const prep = await context({ width: 1440, height: 1000 });
const page = await prep.newPage();
if (args["setup-url"]) {
  await page.goto(args["setup-url"]);
  await settle(page);
  await page.getByLabel("Username").fill(user);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByLabel("Repeat password").fill(password);
  await page.getByRole("button", { name: "Create administrator" }).click();
  await settle(page);
}
await page.goto(`${base}/login`);
await settle(page);
if (await page.getByLabel("Username").count()) {
  await page.getByLabel("Username").fill(user);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await settle(page);
}
await page.goto(`${base}/libraries`);
await settle(page);
const openLibrary = page.getByRole("link", { name: libraryName, exact: true });
if ((await openLibrary.count()) === 0) {
  await page.getByLabel("Library name").fill(libraryName);
  await page.getByRole("button", { name: "Create library" }).click();
  await settle(page);
}
await openLibrary.first().click();
await settle(page);
await page.locator("[data-book-cover], .empty").first().waitFor();
const booksPath = new URL(page.url()).pathname;
const existing = await page.locator("[data-book-cover]").count();
if (existing < books.length) {
  // Books are added through the "Add book" menu's manual dialog.
  await page.getByRole("button", { name: "Add book", exact: true }).click();
  await page.getByRole("menuitem", { name: "Type the details" }).click();
  for (const book of books.slice(existing)) {
    await page.getByLabel("Title", { exact: true }).first().fill(book.title);
    await page.getByLabel("Authors (optional)").fill(book.author);
    if (book.translator)
      await page.getByLabel("Translators (optional)").fill(book.translator);
    if (book.isbn) await page.getByLabel("ISBN (optional)").fill(book.isbn);
    await page.getByLabel("Publication year (optional)").fill(book.year);
    await page.locator("#book-format").selectOption(book.format);
    // Medium is derived from format and only editable for audiobooks.
    if (book.medium && book.format === "Audiobook")
      await page.locator("#book-medium").selectOption(book.medium);
    await page
      .getByRole("dialog")
      .getByRole("button", { name: "Add book", exact: true })
      .click();
    await page.waitForTimeout(1200);
  }
  await page.keyboard.press("Escape");
  await settle(page);
}
// Make sure the reading screens have content.
await page.goto(`${base}/reading`);
await settle(page);
if ((await page.locator('a[href^="/reading/"]').count()) === 0) {
  await page.goto(`${base}${booksPath}`);
  await settle(page);
  // "Start reading" lives in each book's actions menu.
  await page
    .getByRole("button", { name: /^Actions for / })
    .first()
    .click();
  await page.getByRole("menuitem", { name: "Start reading" }).click();
  await settle(page);
  await page.goto(`${base}/reading`);
  await settle(page);
}
const readingPath = await page
  .locator('a[href^="/reading/"]')
  .first()
  .getAttribute("href");
await page.goto(`${base}${booksPath}`);
await settle(page);
const copyPath = await page
  .locator('a[href*="/copies/"]')
  .first()
  .getAttribute("href");
const statePath = join(out, ".session.json");
await prep.storageState({ path: statePath });
await prep.close();

// 2. Screens.
const libraryBase = booksPath.replace(/\/books$/, "");
const screens = [
  ["home", "/"],
  ["libraries", "/libraries"],
  ["books", booksPath],
  ["books-shelf", `${booksPath}#shelf`],
  ["copy", copyPath],
  ["intake", `${libraryBase}/intake`],
  ["invitations", `${libraryBase}/invitations`],
  ["reading", "/reading"],
  ["reading-detail", readingPath],
  ["search", "/search?show=unfinished"],
  ["search-query", "/search?q=the"],
];
const variants = args.full
  ? [
      { id: "wide-light-en", width: 1440, height: 1000 },
      { id: "wide-dark-en", width: 1440, height: 1000, scheme: "dark" },
      { id: "wide-light-tr", width: 1440, height: 1000, lang: "tr" },
      { id: "narrow-light-en", width: 390, height: 844 },
      { id: "narrow-dark-en", width: 390, height: 844, scheme: "dark" },
      { id: "narrow-light-tr", width: 390, height: 844, lang: "tr" },
    ]
  : [
      { id: "wide-light-en", width: 1440, height: 1000 },
      { id: "narrow-light-tr", width: 390, height: 844, lang: "tr" },
      {
        id: "wide-dark-en",
        width: 1440,
        height: 1000,
        scheme: "dark",
        screens: ["books"],
      },
    ];
for (const variant of variants) {
  const ctx = await context({ ...variant, state: statePath });
  const p = await ctx.newPage();
  for (const [name, path] of screens) {
    if (variant.screens && !variant.screens.includes(name)) continue;
    if (!path) continue;
    await shot(p, `${variant.id}-${name}`, async () => {
      const shelf = path.endsWith("#shelf");
      await p
        .evaluate(
          (view) => {
            try {
              window.localStorage.setItem("legivum.libraryView", view);
            } catch {
              // The default view is used.
            }
          },
          shelf ? "shelf" : "covers",
        )
        .catch(() => undefined);
      await p.goto(`${base}${shelf ? path.slice(0, -"#shelf".length) : path}`);
    });
  }
  await ctx.close();
}
await browser.close();

const failed = results.filter((r) => !r.ok);
writeFileSync(
  join(out, "index.md"),
  [
    `# Walk ${new Date().toISOString()}`,
    `Base: ${base}`,
    "",
    ...results.map(
      (r) =>
        `- ${r.ok ? "ok" : "FAIL"} ${r.name}.png${r.ok ? "" : ` — ${r.error}`}`,
    ),
  ].join("\n") + "\n",
);
console.log(
  `${results.length - failed.length}/${results.length} screenshots in ${out}`,
);
process.exit(failed.length ? 1 : 0);

function parseArgs(list) {
  const parsed = {};
  for (let i = 0; i < list.length; i++) {
    const key = list[i].replace(/^--/, "");
    if (list[i + 1] === undefined || list[i + 1].startsWith("--"))
      parsed[key] = true;
    else parsed[key] = list[++i];
  }
  return parsed;
}

function fail(message) {
  console.error(message);
  process.exit(64);
}
