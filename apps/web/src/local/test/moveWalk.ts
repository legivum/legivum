import { LocalBackend } from "../localBackend";
import { createMemoryDisk, createMemoryStore } from "../localStore";
import type { Comparison } from "../move/moveComparison";
import { Mover } from "../move/mover";
import type { TakeBackPlan } from "../move/takeBack";
import { askerOf, fillPhone } from "./phoneBooks";

interface Item extends Readonly<Record<string, unknown>> {
  readonly id: string;
  readonly title: string;
}

/**
 * Copies the invented books of a phone to a real server that has books of its
 * own: the line breaks and the app is closed again and again, then everything is
 * compared, taken back in the middle, and copied once more. `false` when
 * something was not as it should be.
 */
export async function walkMove({
  base,
  books,
  send,
  picture,
  say,
}: {
  readonly base: string;
  readonly books: number;
  readonly send: typeof globalThis.fetch;
  readonly picture: NonNullable<Parameters<typeof fillPhone>[1]["picture"]>;
  readonly say: (line: string) => void;
}): Promise<boolean> {
  let isGood = true;
  let asked = 0;
  let left = Infinity;
  /** How many answers still arrive before one is lost on the way. */
  let losesAfter = Infinity;
  const toServer: typeof globalThis.fetch = async (input, init) => {
    if (left <= 0) throw new TypeError("Failed to fetch");
    left -= 1;
    asked += 1;
    const response = await send(input, init);
    if (!response.ok && response.status !== 404)
      say(
        `${init?.method ?? "GET"} ${response.url} ${response.status.toString()}`,
      );
    losesAfter -= 1;
    if (losesAfter !== 0) return response;
    await response.arrayBuffer();
    throw new TypeError("Failed to fetch");
  };
  const server = {
    origin: base,
    accountId: "trial",
    username: "Trial",
    fetch: toServer,
  };
  const ask = askerOf(toServer, base);
  const itemsOf = async (path: string) =>
    (await ask("GET", path)).items as readonly Item[];
  const planned = (plan: TakeBackPlan) =>
    plan.libraries
      .map(({ outcome }) => JSON.stringify(outcome.removes))
      .join(" ");
  const comparisonOf = (one: Mover): Comparison | null =>
    one.state.phase.kind === "compared" ? one.state.phase.comparison : null;
  const check = (what: string, isRight: boolean, detail = "") => {
    say(`${isRight ? "ok  " : "FAIL"} ${what} ${detail}`);
    if (!isRight) isGood = false;
  };
  const year = new Date().getFullYear();
  /** What an account sees, without what only says how often a list moved. */
  const everything = async () => {
    const items = await itemsOf("/libraries?limit=50");
    const seen: unknown[] = [items];
    for (const { id } of items)
      for (const path of [
        "books?state=Active",
        "books?state=Archived",
        "locations",
      ])
        seen.push(
          await itemsOf(
            `/libraries/${id}/${path}${path === "locations" ? "" : "&limit=50"}`,
          ),
        );
    for (const path of [
      "/readings?limit=50",
      "/reading-sessions?limit=50",
      "/reading-sessions?limit=50&trashed=true",
      "/reading-notes?limit=50",
      "/to-read",
    ])
      seen.push(
        (await itemsOf(path)).filter(
          // A session without a reading goes to the trash and no further.
          ({ readingId }) => !path.includes("trashed") || readingId !== null,
        ),
      );
    seen.push(
      (await ask("GET", `/reading-goals/${year.toString()}`)).targetBooks,
    );
    return JSON.stringify(seen);
  };

  // Somebody keeps books there already.
  const library = await ask("POST", "/libraries", {
    name: "Zaten burada",
    isVisibleOnProfile: false,
  });
  for (const title of ["Eski kitap 1", "Eski kitap 2"]) {
    const book = await ask("POST", `/libraries/${String(library.id)}/books`, {
      title,
      authors: ["Eski yazar"],
      format: "Print",
      copyMedium: "Physical",
      hideFromPublic: false,
    });
    await ask("POST", "/readings", {
      targetKind: "LibraryCatalogEntry",
      targetId: book.catalogEntryId,
      status: "Completed",
      finishedYear: 2020,
    });
    await ask("POST", "/to-read/entries", { title: `İstek ${title}` });
  }
  const goal = await ask("GET", `/reading-goals/${year.toString()}`);
  await ask("PUT", `/reading-goals/${year.toString()}`, {
    targetBooks: 12,
    expectedRevision: goal.revision,
  });
  const before = await everything();

  const disk = createMemoryDisk();
  const phone = await LocalBackend.open(createMemoryStore(disk));
  await fillPhone(phone, {
    books: books,
    picture,
  });
  const open = async () =>
    new Mover(await LocalBackend.open(createMemoryStore(disk)), () =>
      Promise.resolve(server),
    );
  const goals = { [year]: "phone" } as const;

  // Until about a third is there, then it is taken back.
  let mover = await open();
  left = books * 2;
  await mover.start(server, goals);
  await mover.settled();
  check(
    "the line broke",
    mover.state.phase.kind === "waiting",
    JSON.stringify(mover.state.records),
  );
  left = Infinity;
  let plan = await mover.planTakeBack();
  say(`     would go: ${planned(plan)}`);
  let result = await mover.takeBack(plan);
  check(
    "nothing of it stays",
    result.keptCount === 0 && result.stays.length === 0,
  );
  check("what was there is as it was", (await everything()) === before);

  // To the end, closed and broken off every few hundred requests.
  const started = performance.now();
  asked = 0;
  let rounds = 0;
  for (;;) {
    mover = await open();
    left = 150 + rounds * 37;
    losesAfter = rounds % 2 === 1 ? 90 : Infinity;
    if (rounds === 0) await mover.start(server, goals);
    else mover.goOn();
    await mover.settled();
    rounds += 1;
    mover.close();
    if (mover.state.phase.kind === "compared") break;
    if (mover.state.phase.kind !== "waiting") {
      check("goes on", false, JSON.stringify(mover.state.phase));
      break;
    }
  }
  const comparison = comparisonOf(mover);
  say(
    `     ${rounds.toString()} rounds, ${asked.toString()} requests, ${Math.round((performance.now() - started) / 1000).toString()} s`,
  );
  for (const row of comparison?.rows ?? []) say(`     ${JSON.stringify(row)}`);
  check(
    "nothing is missing",
    comparison?.missing.length === 0,
    JSON.stringify(comparison?.missing.slice(0, 5)),
  );
  check(
    "nothing counts as changed there",
    comparison?.theirs.length === 0,
    JSON.stringify(comparison?.theirs.slice(0, 5)),
  );

  const libraries = await itemsOf("/libraries?limit=50");
  const copied = libraries.filter(({ name }) => name !== "Zaten burada");
  check(
    "two new libraries",
    copied.length === 2,
    copied.map(({ activeBookCount }) => String(activeBookCount)).join("+"),
  );
  const list = (await itemsOf("/to-read")).map(({ title }) => title);
  check(
    "the list goes on behind what was there",
    list[0] === "İstek Eski kitap 1" &&
      list.length - 2 ===
        comparison?.rows.find(({ what }) => what === "toRead")?.phone,
    list.slice(0, 4).join(", "),
  );

  left = Infinity;
  mover = await open();
  plan = await mover.planTakeBack();
  say(`     would go: ${planned(plan)}`);
  result = await mover.takeBack(plan);
  check(
    "all of it can be taken back",
    result.keptCount === 0 && result.stays.length === 0,
    JSON.stringify(result.stays),
  );
  check("what was there is as it was", (await everything()) === before);

  // Once more, and this time it stays.
  mover = await open();
  await mover.start(server, goals);
  await mover.settled();
  check("copied once more", comparisonOf(mover)?.missing.length === 0);
  check("changes over", await mover.switchOver());
  return isGood;
}
