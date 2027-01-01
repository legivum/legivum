// The same steps against the server and against the phone. Ids and times differ
// each time, so the answers are written down with names in their place.
export interface Answer {
  readonly step: string;
  readonly status: number;
  readonly body: unknown;
}

const PICTURE =
  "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";

export async function runScenario(
  send: (
    method: string,
    path: string,
    options?: { body?: unknown; png?: Uint8Array<ArrayBuffer>; key?: string },
  ) => Promise<Response>,
): Promise<Answer[]> {
  const answers: Answer[] = [];
  const ids = new Map<string, string>();
  const plain = (value: unknown): unknown => {
    if (Array.isArray(value)) return value.map(plain);
    if (value !== null && typeof value === "object")
      return Object.fromEntries(
        Object.entries(value)
          .sort(([a], [b]) => a.localeCompare(b))
          .map(([name, item]) => [name, plain(item)]),
      );
    if (typeof value !== "string") return value;
    if (/^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/u.test(value)) {
      if (!ids.has(value)) ids.set(value, `id ${(ids.size + 1).toString()}`);
      return ids.get(value);
    }
    return /^\d{4}-\d\d-\d\dT[\d:.]+(Z|\+00:00)$/u.test(value) ? "time" : value;
  };
  const ask = async (
    step: string,
    ...request: Parameters<typeof send>
  ): Promise<Record<string, unknown>> => {
    const response = await send(...request);
    const type = response.headers.get("Content-Type") ?? "";
    const body = (
      type.includes("json") ? await response.json() : type
    ) as Record<string, unknown>;
    // The words of a refusal are for people; the number is what screens use.
    answers.push({
      step,
      status: response.status,
      body: response.ok ? plain(body) : null,
    });
    return body;
  };
  const run = Date.now().toString(16).slice(-9);
  const key = (index: number) =>
    `01989d56-e1db-7d8f-8f38-${run}${index.toString().padStart(3, "0")}`;
  const png = Uint8Array.from(atob(PICTURE), (c) => c.charCodeAt(0));

  await ask("no library yet", "GET", "/libraries?limit=20");
  const newLibrary = {
    name: "  Ev  ",
    description: null,
    isVisibleOnProfile: false,
  };
  const library = await ask("create a library", "POST", "/libraries", {
    body: newLibrary,
    key: key(1),
  });
  await ask("create it again", "POST", "/libraries", {
    body: newLibrary,
    key: key(1),
  });
  await ask("same key, other name", "POST", "/libraries", {
    body: { ...newLibrary, name: "Yazlık" },
    key: key(1),
  });
  await ask("a name of spaces", "POST", "/libraries", {
    body: { ...newLibrary, name: "   " },
    key: key(2),
  });
  const at = `/libraries/${String(library.id)}`;
  const book = {
    title: " Işık Bahçesi ",
    subtitle: "",
    isbn: "978-0-306-40615-7",
    authors: ["Bir Yazar", "Öteki Yazar"],
    translators: ["Bir Çevirmen"],
    publisher: "Deneme Yayınları",
    publicationYear: 1999,
    pageCount: 321,
    seriesTitle: "Bahçeler",
    seriesNumber: "2",
    format: "Print",
    copyMedium: "Physical",
    binding: "Paperback",
    note: "Kapağı yıpranmış",
    hideFromPublic: false,
  };
  const copy = await ask("add a book", "POST", `${at}/books`, {
    body: book,
    key: key(3),
  });
  await ask("add it again", "POST", `${at}/books`, { body: book, key: key(3) });
  await ask("same key, other book", "POST", `${at}/books`, {
    body: { ...book, title: "Başka" },
    key: key(3),
  });
  await ask("a wrong ISBN", "POST", `${at}/books`, {
    body: { ...book, isbn: "9780306406158" },
    key: key(4),
  });
  await ask("a book without a title", "POST", `${at}/books`, {
    body: { ...book, title: " " },
    key: key(5),
  });
  await ask("an e-book on paper", "POST", `${at}/books`, {
    body: { ...book, format: "EBook" },
    key: key(6),
  });
  await ask("a small second book", "POST", `${at}/books`, {
    body: {
      title: "Çorak Ülke",
      format: "EBook",
      copyMedium: "Digital",
      hideFromPublic: false,
    },
    key: key(7),
  });
  const entry = `${at}/catalog-entries/${String(copy.catalogEntryId)}`;
  await ask("no cover yet", "GET", `${entry}/cover`);
  await ask("no picture yet", "GET", `${entry}/cover/content`);
  await ask("give a cover", "PUT", `${entry}/cover?expectedRevision=0`, {
    png,
    key: key(8),
  });
  await ask("give it again", "PUT", `${entry}/cover?expectedRevision=0`, {
    png,
    key: key(8),
  });
  await ask("an old revision", "PUT", `${entry}/cover?expectedRevision=0`, {
    png,
    key: key(9),
  });
  await ask("give a spine", "PUT", `${entry}/cover/spine?expectedRevision=1`, {
    png,
    key: key(10),
  });
  await ask("the cover", "GET", `${entry}/cover`);
  await ask("its picture", "GET", `${entry}/cover/content`);
  await ask("the spine", "GET", `${entry}/cover/spine/content`);
  await ask("the library with its count", "GET", at);
  await ask(
    "the books, newest first",
    "GET",
    `${at}/books?limit=50&state=Active&sort=Newest`,
  );
  await ask(
    "the books by title",
    "GET",
    `${at}/books?limit=50&state=Active&sort=Title`,
  );
  await ask(
    "the archive",
    "GET",
    `${at}/books?limit=50&state=Archived&sort=Newest`,
  );
  await ask("the page of the book", "GET", `${at}/copies/${String(copy.id)}`);
  await ask("its edition", "GET", entry);
  await ask("the places", "GET", `${at}/locations`);
  await ask(
    "take the cover away",
    "DELETE",
    `${entry}/cover?expectedRevision=2`,
    { key: key(11) },
  );
  await ask("the cover is gone", "GET", `${entry}/cover`);
  await ask(
    "another library",
    "GET",
    "/libraries/01989d56-e1db-7d8f-8f38-4f4b5ec04de7",
  );
  return answers;
}
