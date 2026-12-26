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

afterEach(() => {
  cleanup();
  window.localStorage.clear();
});

async function open(
  books: Map<string, number>,
  renamed: unknown[],
  kind: "publishers" | "authors" = "publishers",
) {
  const path = `/api/v1/libraries/${libraryId}/${kind}`;
  apiWorker.use(
    authenticatedMe(),
    http.get(path, () =>
      HttpResponse.json({
        items: [...books].map(([name, bookCount]) => ({ name, bookCount })),
      }),
    ),
    http.post(`${path}/rename`, async ({ request }) => {
      const body = (await request.json()) as {
        names: string[];
        newName: string;
      };
      renamed.push(body);
      let changedBooks = 0;
      for (const name of body.names) {
        changedBooks += books.get(name) ?? 0;
        books.delete(name);
      }
      books.set(body.newName, (books.get(body.newName) ?? 0) + changedBooks);
      return HttpResponse.json({ changedBooks });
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
              pathname: `/libraries/${libraryId}/${kind}`,
              state: { libraryName: "Home", libraryRole: "Owner" },
            },
          ],
        })}
      />
    </I18nextProvider>,
  );
}

describe("publisher names", () => {
  it("changes nothing until the reader confirms a suggestion", async () => {
    const renamed: unknown[] = [];
    await open(
      new Map([
        ["Is Bankasi Kültür Yayinlari", 2],
        ["Türkiye İş Bankası", 3],
        ["İş Bankası Kültür Yayınları", 4],
        ["Metis", 1],
      ]),
      renamed,
    );

    const similar = await screen.findByRole("region", {
      name: "Perhaps the same publisher",
    });
    expect(within(similar).getAllByRole("listitem")).toHaveLength(4);
    expect(within(similar).queryByText("Metis")).toBeNull();
    expect(within(similar).getByLabelText("Name for all of them")).toHaveValue(
      "İş Bankası Kültür Yayınları",
    );
    expect(renamed).toEqual([]);

    // One of them does not belong here.
    await userEvent.click(
      within(similar).getByRole("checkbox", { name: /Türkiye İş Bankası/ }),
    );
    await userEvent.click(
      within(similar).getByRole("button", { name: "Change 2 books" }),
    );

    expect(
      await screen.findByText("The publisher of 2 books was changed."),
    ).toBeVisible();
    expect(renamed).toEqual([
      {
        names: ["Is Bankasi Kültür Yayinlari"],
        newName: "İş Bankası Kültür Yayınları",
      },
    ]);
    // The list was read again: four books and the two changed ones.
    expect((await screen.findAllByText("6 books"))[0]).toBeVisible();
  });

  it("gives names chosen by hand one name", async () => {
    const renamed: unknown[] = [];
    await open(
      new Map([
        ["Can", 1],
        ["Can Sanat ve Çocuk", 2],
      ]),
      renamed,
    );

    expect(await screen.findByText("No spellings look alike.")).toBeVisible();
    await userEvent.click(screen.getByRole("checkbox", { name: /^Can 1/ }));
    await userEvent.click(screen.getByRole("checkbox", { name: /Çocuk/ }));
    await userEvent.click(
      screen.getByRole("button", { name: "Give the chosen names one name" }),
    );
    const dialog = await screen.findByRole("dialog");
    await userEvent.fill(
      within(dialog).getByLabelText("Name for all of them"),
      "Can Yayınları",
    );
    await userEvent.click(
      within(dialog).getByRole("button", { name: "Change 3 books" }),
    );

    expect(
      await screen.findByText("The publisher of 3 books was changed."),
    ).toBeVisible();
    expect(renamed).toEqual([
      { names: ["Can", "Can Sanat ve Çocuk"], newName: "Can Yayınları" },
    ]);
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(
      await screen.findByRole("checkbox", { name: "Can Yayınları 3 books" }),
    ).not.toBeChecked();
  });
});

describe("author names", () => {
  it("offers one name for the spellings of one person", async () => {
    const renamed: unknown[] = [];
    await open(
      new Map([
        ["Friedrich Nietzsche", 5],
        ["Friedrich Wilhelm Nietzsche", 3],
        ["Cicero", 2],
      ]),
      renamed,
      "authors",
    );

    expect(
      await screen.findByRole("heading", { name: "Author names" }),
    ).toBeVisible();
    const similar = await screen.findByRole("region", {
      name: "Perhaps the same person",
    });
    expect(within(similar).queryByText("Cicero")).toBeNull();
    await userEvent.click(
      within(similar).getByRole("button", { name: "Change 3 books" }),
    );

    expect(
      await screen.findByText("The author of 3 books was changed."),
    ).toBeVisible();
    expect(renamed).toEqual([
      {
        names: ["Friedrich Wilhelm Nietzsche"],
        newName: "Friedrich Nietzsche",
      },
    ]);
  });
});
