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
import { deletePartitions } from "../../offline/offlineSessionTestSupport";

const thisYear = new Date().getFullYear();

afterEach(async () => {
  cleanup();
  // What the layer kept would be sent in the next test.
  await deletePartitions();
  window.localStorage.clear();
});

// One goal kept the way the server keeps it, for the current year only.
async function open(
  path: string,
  goal: { targetBooks: number | null; finishedBooks: number; revision: number },
) {
  const requests: unknown[] = [];
  const url = `/api/v1/reading-goals/${String(thisYear)}`;
  const answer = () =>
    HttpResponse.json({
      year: thisYear,
      targetBooks: goal.targetBooks,
      finishedBooks: goal.finishedBooks,
      revision: goal.targetBooks === null ? null : goal.revision,
    });
  apiWorker.use(
    authenticatedMe(),
    http.get("/api/v1/reading-goals/:year", ({ params }) =>
      Number(params.year) === thisYear
        ? answer()
        : new HttpResponse(null, { status: 503 }),
    ),
    http.put(url, async ({ request }) => {
      const body = (await request.json()) as {
        targetBooks: number;
        expectedRevision: number | null;
      };
      requests.push(body);
      if (
        body.expectedRevision !==
        (goal.targetBooks === null ? null : goal.revision)
      )
        return new HttpResponse(null, { status: 409 });
      goal.targetBooks = body.targetBooks;
      goal.revision += 1;
      return answer();
    }),
    http.delete(url, ({ request }) => {
      requests.push(new URL(request.url).search);
      goal.targetBooks = null;
      return new HttpResponse(null, { status: 204 });
    }),
  );
  render(
    <I18nextProvider
      i18n={await createAppI18n({ storage: window.localStorage })}
    >
      <RouterProvider
        router={createMemoryRouter(appRoutes, { initialEntries: [path] })}
      />
    </I18nextProvider>,
  );
  const section = await screen.findByRole("region", { name: "Reading goal" });
  return { requests, section };
}

describe("the yearly reading goal", () => {
  it("is set, changed and removed on the home page", async () => {
    const goal = {
      targetBooks: null as number | null,
      finishedBooks: 5,
      revision: 0,
    };
    const { requests, section } = await open("/", goal);
    expect(
      within(section).getByText("You finished 5 books so far."),
    ).toBeVisible();

    await userEvent.click(
      within(section).getByRole("button", {
        name: `Set a goal for ${String(thisYear)}`,
      }),
    );
    const target = screen.getByLabelText("Books to finish");
    await userEvent.fill(target, "0");
    await userEvent.click(screen.getByRole("button", { name: "Save goal" }));
    expect(
      screen.getByText("Enter a whole number from 1 to 1000."),
    ).toBeVisible();
    expect(requests).toEqual([]);

    await userEvent.fill(target, "24");
    await userEvent.click(screen.getByRole("button", { name: "Save goal" }));
    expect(
      await screen.findByText(`${String(thisYear)}: 5 of 24 books`),
    ).toBeVisible();
    expect(within(section).getByText("19 books to go")).toBeVisible();
    expect(screen.queryByRole("dialog")).toBeNull();

    const change = within(section).getByRole("button", {
      name: `Change the goal for ${String(thisYear)}`,
    });
    await userEvent.click(change);
    await userEvent.fill(screen.getByLabelText("Books to finish"), "5");
    await userEvent.click(screen.getByRole("button", { name: "Save goal" }));
    expect(await screen.findByText("You reached your goal.")).toBeVisible();

    await userEvent.click(change);
    await userEvent.click(screen.getByRole("button", { name: "Remove goal" }));
    expect(
      await screen.findByText(`No goal for ${String(thisYear)}`),
    ).toBeVisible();
    expect(requests).toEqual([
      { targetBooks: 24, expectedRevision: null },
      { targetBooks: 5, expectedRevision: 1 },
      "?expectedRevision=2",
    ]);
  });

  it("does not overwrite a goal changed on another device", async () => {
    const goal = {
      targetBooks: 10 as number | null,
      finishedBooks: 1,
      revision: 1,
    };
    const { section } = await open("/reading", goal);
    await userEvent.click(
      within(section).getByRole("button", { name: /^Change the goal/ }),
    );
    goal.targetBooks = 40;
    goal.revision = 2;
    await userEvent.fill(screen.getByLabelText("Books to finish"), "12");
    await userEvent.click(screen.getByRole("button", { name: "Save goal" }));

    expect(
      await screen.findByText(
        "This goal changed on another device. Close and open it again.",
      ),
    ).toBeVisible();
    expect(goal.targetBooks).toBe(40);
    expect(within(section).getByText(/1 of 40 books/)).toBeInTheDocument();
  });
});
