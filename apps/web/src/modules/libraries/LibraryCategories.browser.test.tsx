import { cleanup, render, screen, within } from "@testing-library/react";
import { http, HttpResponse } from "msw";
import { I18nextProvider } from "react-i18next";
import { createMemoryRouter, RouterProvider } from "react-router";
import { afterEach, describe, expect, it } from "vitest";
import { userEvent } from "vitest/browser";

import { appRoutes } from "../../app/router";
import { createAppI18n } from "../../shared/i18n/i18n";
import { apiWorker } from "../../test/mocks/apiWorker";
import { authenticatedMe } from "../../test/mocks/identityHandlers";

const libraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de7";
const base = `/api/v1/libraries/${libraryId}`;

afterEach(() => {
  cleanup();
  window.localStorage.clear();
});

interface Category {
  id: string;
  name: string;
  subject: string | null;
  books: Set<string>;
}

// A library that keeps its categories the way the server does.
async function open(path: string, titles: string[], categories: Category[]) {
  const entry = (index: number) => `entry-${String(index)}`;
  const give = (entryId: string, names: readonly string[]) => {
    for (const name of names) {
      const known = categories.find((category) => category.name === name);
      if (known !== undefined) known.books.add(entryId);
      else
        categories.push({
          id: `category-${name}`,
          name,
          subject: null,
          books: new Set([entryId]),
        });
    }
  };
  apiWorker.use(
    authenticatedMe(),
    http.get(`${base}/books`, ({ request }) => {
      const wanted = new URL(request.url).searchParams.get("category");
      const inIt = categories.find((category) => category.id === wanted)?.books;
      return HttpResponse.json({
        items: titles.flatMap((title, index) =>
          wanted !== null && inIt?.has(entry(index)) !== true
            ? []
            : [
                {
                  id: `copy-${String(index)}`,
                  catalogEntryId: entry(index),
                  workId: `0198ba45-4b40-7d87-b299-5099e34e0a0${String(index)}`,
                  title,
                  subtitle: null,
                  isbn: null,
                  format: "Print",
                  medium: "Physical",
                  scope: "Local",
                  sharedEditionId: null,
                  authors: ["Somebody"],
                  translators: [],
                  state: "Active",
                  hideFromPublic: false,
                  canEditMetadata: true,
                  revision: 1,
                  createdAt: "2026-08-17T12:00:00Z",
                  pageCount: null,
                  durationSeconds: null,
                  coverDesign: null,
                  publicationYear: null,
                  spineAspect: null,
                  hasCover: false,
                  coverRevision: null,
                },
              ],
        ),
        nextCursor: null,
      });
    }),
    http.get(`${base}/categories`, () =>
      HttpResponse.json({
        items: categories.map(({ books, ...category }) => ({
          ...category,
          bookCount: books.size,
        })),
      }),
    ),
    http.get(`${base}/catalog-entries/:entryId/categories`, ({ params }) =>
      HttpResponse.json({
        items: categories
          .filter(({ books }) => books.has(String(params.entryId)))
          .map(({ id, name }) => ({ id, name })),
      }),
    ),
    http.put(
      `${base}/catalog-entries/:entryId/categories`,
      async ({ params, request }) => {
        const { names } = (await request.json()) as { names: string[] };
        const entryId = String(params.entryId);
        for (const { books } of categories) books.delete(entryId);
        give(entryId, names);
        return HttpResponse.json({ items: [] });
      },
    ),
    http.post(`${base}/categories/change-books`, async ({ request }) => {
      const body = (await request.json()) as {
        catalogEntryIds: string[];
        add: string[];
      };
      for (const entryId of body.catalogEntryIds) give(entryId, body.add);
      return new HttpResponse(null, { status: 204 });
    }),
    http.put(`${base}/categories/:id`, async ({ params, request }) => {
      const body = (await request.json()) as {
        name: string;
        subject: string | null;
      };
      if (
        categories.some(
          ({ id, name }) => id !== params.id && name === body.name,
        )
      )
        return HttpResponse.json(
          { code: "legivum.libraries.category_name_taken" },
          { status: 409 },
        );
      const category = categories.find(({ id }) => id === params.id);
      Object.assign(category ?? {}, body);
      return new HttpResponse(null, { status: 204 });
    }),
    http.delete(`${base}/categories/:id`, ({ params }) => {
      categories.splice(
        categories.findIndex(({ id }) => id === params.id),
        1,
      );
      return new HttpResponse(null, { status: 204 });
    }),
  );
  render(
    <I18nextProvider
      i18n={await createAppI18n({ storage: window.localStorage })}
    >
      <RouterProvider
        router={createMemoryRouter(appRoutes, {
          initialEntries: [
            {
              pathname: `/libraries/${libraryId}/${path}`,
              state: { libraryName: "Home", libraryRole: "Owner" },
            },
          ],
        })}
      />
    </I18nextProvider>,
  );
  return categories;
}

const category = (name: string, ...entries: number[]): Category => ({
  id: `category-${name}`,
  name,
  subject: null,
  books: new Set(entries.map((index) => `entry-${String(index)}`)),
});

describe("categories in a library", () => {
  it("are given to one book and show only its books", async () => {
    const categories = await open(
      "books",
      ["The Republic", "Emma"],
      [category("Poetry"), category("Novels", 1)],
    );
    await userEvent.click(
      await screen.findByRole("button", { name: /The Republic/ }),
    );
    await userEvent.click(screen.getByRole("menuitem", { name: "Categories" }));
    const dialog = await screen.findByRole("dialog");
    await userEvent.click(
      await within(dialog).findByRole("checkbox", { name: "Poetry" }),
    );
    // Not added with the button: it counts all the same.
    await userEvent.fill(
      within(dialog).getByLabelText("New category"),
      "Philosophy",
    );
    await userEvent.click(within(dialog).getByRole("button", { name: "Save" }));

    expect(await screen.findByText("Categories saved.")).toBeVisible();
    expect(categories.map(({ name, books }) => [name, [...books]])).toEqual([
      ["Poetry", ["entry-0"]],
      ["Novels", ["entry-1"]],
      ["Philosophy", ["entry-0"]],
    ]);

    const filter = screen.getByLabelText("Category");
    await expect.element(filter).toHaveTextContent(/Philosophy \(1\)/);
    await userEvent.selectOptions(filter, "Philosophy (1)");
    await expect
      .poll(() => screen.queryByRole("heading", { name: "Emma" }))
      .toBeNull();
    expect(screen.getByRole("heading", { name: "The Republic" })).toBeVisible();
  });

  it("are given to several books at once", async () => {
    const categories = await open("books", ["One", "Two", "Three"], []);
    await screen.findByRole("heading", { name: "One" });
    await userEvent.click(
      screen.getByRole("button", { name: "Library actions" }),
    );
    await userEvent.click(
      screen.getByRole("menuitem", { name: "Choose several books" }),
    );
    expect(
      screen.getByRole("button", { name: "Give categories" }),
    ).toBeDisabled();
    await userEvent.click(screen.getByRole("checkbox", { name: "One" }));
    await userEvent.click(screen.getByRole("checkbox", { name: "Three" }));
    expect(screen.getByText("2 books chosen")).toBeVisible();
    await userEvent.click(
      screen.getByRole("button", { name: "Give categories" }),
    );
    await userEvent.fill(await screen.findByLabelText("New category"), "Loved");
    await userEvent.click(screen.getByRole("button", { name: "Save" }));

    expect(await screen.findByText("Categories saved.")).toBeVisible();
    expect([...(categories[0]?.books ?? [])]).toEqual(["entry-0", "entry-2"]);
    expect(screen.queryByRole("checkbox", { name: "One" })).toBeNull();
  });

  it("are renamed, tied to a common subject and removed on their page", async () => {
    const categories = await open(
      "categories",
      [],
      [category("Philosophy", 0, 1), category("Mine")],
    );
    await userEvent.click(
      await screen.findByRole("button", {
        name: "Tie to the common subject Philosophy",
      }),
    );
    expect(await screen.findByText("Common subject: Philosophy")).toBeVisible();
    expect(categories[0]?.subject).toBe("philosophy");

    await userEvent.click(screen.getByRole("button", { name: "Change Mine" }));
    const name = screen.getByLabelText("Name");
    await userEvent.fill(name, "Philosophy");
    await userEvent.click(screen.getByRole("button", { name: "Save" }));
    expect(
      await screen.findByText(
        "This library already has a category with this name.",
      ),
    ).toBeVisible();
    await userEvent.fill(name, "Ours");
    await userEvent.click(screen.getByRole("button", { name: "Save" }));
    await userEvent.click(
      await screen.findByRole("button", { name: "Change Ours" }),
    );
    await userEvent.click(
      screen.getByRole("button", { name: "Remove category" }),
    );
    expect(categories).toHaveLength(2);
    await userEvent.click(
      screen.getByRole("button", { name: "Remove it; the books stay" }),
    );
    await expect
      .poll(() => screen.queryByRole("button", { name: "Change Ours" }))
      .toBeNull();
    expect(categories.map(({ name: left }) => left)).toEqual(["Philosophy"]);
  });
});
