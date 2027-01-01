// node scripts/local/tryMove.mjs <address> <session file> [books]
// Copies the invented books of a phone to a fresh, throwaway server: the line
// breaks and the app is closed again and again, then everything is compared,
// taken back in the middle, and copied once more. Never use a server somebody
// keeps books on. `askServer.ts` signs in and writes the session file.
import { readFileSync } from "node:fs";
import { deflateSync, crc32 } from "node:zlib";
import { createServer } from "vite";

const [base = "", sessionFile = "", count = "300"] = process.argv.slice(2);
const session = JSON.parse(readFileSync(sessionFile, "utf8"));
const vite = await createServer({
  server: { middlewareMode: true },
  appType: "custom",
  logLevel: "error",
});
const load = (file) => vite.ssrLoadModule(`/src/local/${file}.ts`);
const { LocalBackend } = await load("localBackend");
const { createMemoryDisk, createMemoryStore } = await load("localStore");
const { askerOf, fillPhone } = await load("test/phoneBooks");
const { Mover } = await load("move/mover");

/** A plain picture with its own size and colour. */
function png(width, height, colour) {
  const chunk = (type, data) => {
    const body = Buffer.concat([Buffer.from(type), data]);
    const out = Buffer.alloc(8 + body.length);
    out.writeUInt32BE(data.length);
    body.copy(out, 4);
    out.writeUInt32BE(crc32(body), 4 + body.length);
    return out;
  };
  const head = Buffer.alloc(13);
  head.writeUInt32BE(width);
  head.writeUInt32BE(height, 4);
  head.set([8, 2, 0, 0, 0], 8);
  const line = Buffer.alloc(1 + width * 3);
  for (let at = 1; at < line.length; at += 1)
    line[at] = (colour + at * 7) % 256;
  const rows = Buffer.concat(Array.from({ length: height }, () => line));
  return new Blob(
    [
      Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]),
      chunk("IHDR", head),
      chunk("IDAT", deflateSync(rows)),
      chunk("IEND", Buffer.alloc(0)),
    ],
    { type: "image/png" },
  );
}

let asked = 0;
let left = Infinity;
/** How many answers still arrive before one is lost on the way. */
let losesAfter = Infinity;
const toServer = async (input, init = {}) => {
  if (left <= 0) throw new TypeError("Failed to fetch");
  left -= 1;
  asked += 1;
  const response = await fetch(input, {
    ...init,
    headers: {
      ...init.headers,
      Cookie: session.cookie,
      Origin: base,
      "X-CSRF-Token": session.csrf,
    },
  });
  if (!response.ok && response.status !== 404)
    console.log(
      init.method,
      input,
      response.status,
      await response.clone().text(),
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
const check = (what, isRight, detail) => {
  console.log(isRight ? "ok  " : "FAIL", what, detail ?? "");
  if (!isRight) process.exitCode = 1;
};
/** What an account sees, without what only says how often a list moved. */
const everything = async () => {
  const { items } = await ask("GET", "/libraries?limit=50");
  const seen = [items];
  for (const { id } of items)
    for (const path of [
      "books?state=Active",
      "books?state=Archived",
      "locations",
    ])
      seen.push(
        (
          await ask(
            "GET",
            `/libraries/${id}/${path}${path === "locations" ? "" : "&limit=50"}`,
          )
        ).items,
      );
  for (const path of [
    "/readings?limit=50",
    "/reading-sessions?limit=50",
    "/reading-sessions?limit=50&trashed=true",
    "/reading-notes?limit=50",
    "/to-read",
  ])
    seen.push(
      (await ask("GET", path)).items.filter(
        // A session without a reading goes to the trash and no further.
        ({ readingId }) => !path.includes("trashed") || readingId !== null,
      ),
    );
  seen.push(
    (await ask("GET", `/reading-goals/${new Date().getFullYear()}`))
      .targetBooks,
  );
  return JSON.stringify(seen);
};

// Somebody keeps books there already.
const year = new Date().getFullYear();
const library = await ask("POST", "/libraries", {
  name: "Zaten burada",
  isVisibleOnProfile: false,
});
for (const title of ["Eski kitap 1", "Eski kitap 2"]) {
  const book = await ask("POST", `/libraries/${library.id}/books`, {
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
const goal = await ask("GET", `/reading-goals/${year}`);
await ask("PUT", `/reading-goals/${year}`, {
  targetBooks: 12,
  expectedRevision: goal.revision,
});
const before = await everything();

const disk = createMemoryDisk();
const phone = await LocalBackend.open(createMemoryStore(disk));
await fillPhone(phone, {
  books: Number(count),
  picture: (index, side) => {
    const width = side === "front" ? 400 + (index % 200) : 60 + (index % 30);
    const height = 620 + (index % 90);
    return { blob: png(width, height, index), width, height };
  },
});
const open = async () =>
  new Mover(await LocalBackend.open(createMemoryStore(disk)), () =>
    Promise.resolve(server),
  );
const goals = { [year]: "phone" };

// Until about a third is there, then it is taken back.
let mover = await open();
left = Number(count) * 2;
await mover.start(server, goals);
await mover.settled();
check(
  "the line broke",
  mover.state.phase.kind === "waiting",
  JSON.stringify(mover.state.records),
);
left = Infinity;
let plan = await mover.planTakeBack();
console.log(
  "     would go:",
  plan.libraries
    .map(({ outcome }) => JSON.stringify(outcome.removes))
    .join(" "),
);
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
const { comparison } = mover.state.phase;
console.log(
  `     ${rounds} rounds, ${asked} requests, ${Math.round((performance.now() - started) / 1000)} s`,
);
for (const row of comparison?.rows ?? [])
  console.log("    ", JSON.stringify(row));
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
for (const sent of mover.data?.all?.("sent") ?? [])
  if (sent.refused) console.log(sent);

const libraries = (await ask("GET", "/libraries?limit=50")).items;
const copied = libraries.filter(({ name }) => name !== "Zaten burada");
check(
  "two new libraries",
  copied.length === 2,
  copied.map(({ activeBookCount }) => activeBookCount).join("+"),
);
const list = (await ask("GET", "/to-read")).items.map(({ title }) => title);
check(
  "the list goes on behind what was there",
  list[0] === "İstek Eski kitap 1" &&
    list.length ===
      comparison.rows.find(({ what }) => what === "toRead").phone + 2,
  list.slice(0, 4).join(", "),
);

left = Infinity;
mover = await open();
plan = await mover.planTakeBack();
console.log(
  "     would go:",
  plan.libraries
    .map(({ outcome }) => JSON.stringify(outcome.removes))
    .join(" "),
);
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
check("copied once more", mover.state.phase.comparison?.missing.length === 0);
check("changes over", await mover.switchOver());
await vite.close();
