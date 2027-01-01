import { expect, it } from "vitest";

import { LocalBackend } from "./localBackend";
import { createMemoryDisk, createMemoryStore } from "./localStore";
import { runScenario } from "./test/scenario";
import serverAnswers from "./test/serverAnswers.json";

const senderOf =
  (backend: LocalBackend): Parameters<typeof runScenario>[0] =>
  (method, path, { body, png, key } = {}) =>
    backend.fetch(`https://localhost/api/v1${path}`, {
      method,
      ...(png === undefined && body === undefined
        ? {}
        : { body: png ?? JSON.stringify(body) }),
      headers: {
        "Content-Type": png === undefined ? "application/json" : "image/png",
        ...(key === undefined ? {} : { "Idempotency-Key": key }),
      },
    });

it("answers as the server does", async () => {
  const backend = await LocalBackend.open(
    createMemoryStore(createMemoryDisk()),
  );
  expect(await runScenario(senderOf(backend))).toEqual(serverAnswers);
});

it("still knows everything after the app was closed", async () => {
  const disk = createMemoryDisk();
  const first = await LocalBackend.open(createMemoryStore(disk));
  await first.begin();
  await runScenario(senderOf(first));
  const read = async (backend: LocalBackend) => {
    const send = senderOf(backend);
    const libraries = (await (
      await send("GET", "/libraries?limit=20")
    ).json()) as { items: { id: string }[] };
    const books = await send(
      "GET",
      `/libraries/${libraries.items[0]?.id ?? ""}/books?limit=50`,
    );
    return [backend.profile, libraries, (await books.json()) as unknown];
  };
  const before = await read(first);
  expect(await read(await LocalBackend.open(createMemoryStore(disk)))).toEqual(
    before,
  );
});
