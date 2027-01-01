// The same steps against the server and against the phone. Ids and times differ
// each time, so the answers are written down with names in their place.
export interface Answer {
  readonly step: string;
  readonly status: number;
  readonly body: unknown;
}

const PICTURE =
  "iVBORw0KGgoAAAANSUhEUgAAACgAAAA8CAIAAACb22+3AAASSElEQVR42hXXIavyYBjGcYOIYeEghgURw4KIYUHEsCBiWBA5YUHEsCBiWBAx/IOIYUHEsCBiWDjICQsihoWDGBZEDAsihgURw4KIH+L1fb7ADx5urvu6I5EIsQhChEQEMUI6ghQhF0GOUIygRKhEUCPUI2gRmhH0CJ0IRoR+BCKMIpgRphGsCIsIdoRVBCfCJoIbYRfBi3CM4Ee4RAgi3COEEV4RIpEosShClEQUMUo6ihQlF0WOUoyiRKlEUaPUo2hRmlH0KJ0oRpR+FKKMophRplGsKIsodpRVFCfKJoobZRfFi3KM4ke5RAmi3KOEUV7RDxwnFkeIk4gjxknHkeLk4shxinGUOJU4apx6HC1OM44epxPHiNOPQ5xRHDPONI4VZxHHjrOK48TZxHHj7OJ4cY5x/DiXOEGce5wwziv+gQViAoJAQkAUSAtIAjkBWaAooAhUBFSBuoAm0BTQBToChkBfAIGRgCkwFbAEFgK2wErAEdgIuAI7AU/gKOALXAQCgbtAKPASPvAXsS+ELxJfiF+kv5C+yH0hf1H8Qvmi8oX6Rf0L7YvmF/oXnS+ML/pf8MXoC/OL6RfWF4sv7C9WXzhfbL5wv9h94X1x/ML/4vJF8MX9i/CL19cHThJLIiRJJBGTpJNISXJJ5CTFJEqSShI1ST2JlqSZRE/SSWIk6SchySiJmWSaxEqySGInWSVxkmySuEl2SbwkxyR+kkuSIMk9SZjklfzAIjERQSQhIoqkRSSRnIgsUhRRRCoiqkhdRBNpiugiHRFDpC+CyEjEFJmKWCILEVtkJeKIbERckZ2IJ3IU8UUuIoHIXSQUeYkfOEUshZAikUJMkU4hpcilkFMUUygpKinUFPUUWopmCj1FJ4WRop+CFKMUZoppCivFIoWdYpXCSbFJ4abYpfBSHFP4KS4pghT3FGGKV+oDZ4hlEDIkMogZ0hmkDLkMcoZiBiVDJYOaoZ5By9DMoGfoZDAy9DOQYZTBzDDNYGVYZLAzrDI4GTYZ3Ay7DF6GYwY/wyVDkOGeIczwynxgiZiEIJGQECXSEpJETkKWKEooEhUJVaIuoUk0JXSJjoQh0ZdAYiRhSkwlLImFhC2xknAkNhKuxE7CkzhK+BIXiUDiLhFKvKQPnCWWRciSyCJmSWeRsuSyyFmKWZQslSxqlnoWLUszi56lk8XI0s9CllEWM8s0i5VlkcXOssriZNlkcbPssnhZjln8LJcsQZZ7ljDLK/uB88TyCHkSecQ86TxSnlweOU8xj5KnkkfNU8+j5Wnm0fN08hh5+nnIM8pj5pnmsfIs8th5VnmcPJs8bp5dHi/PMY+f55InyHPPE+Z55T+wTExGkEnIiDJpGUkmJyPLFGUUmYqMKlOX0WSaMrpMR8aQ6csgM5IxZaYylsxCxpZZyTgyGxlXZifjyRxlfJmLTCBzlwllXvIHLhArIBRIFBALpAtIBXIF5ALFAkqBSgG1QL2AVqBZQC/QKWAU6BegwKiAWWBawCqwKGAXWBVwCmwKuAV2BbwCxwJ+gUuBoMC9QFjgVfjAJWIlhBKJEmKJdAmpRK6EXKJYQilRKaGWqJfQSjRL6CU6JYwS/RKUGJUwS0xLWCUWJewSqxJOiU0Jt8SuhFfiWMIvcSkRlLiXCEu8Sh9YIaYgKCQURIW0gqSQU5AVigqKQkVBVagraApNBV2ho2Ao9BVQGCmYClMFS2GhYCusFByFjYKrsFPwFI4KvsJFIVC4K4QKL+UDl4mVEcokyohl0mWkMrkycpliGaVMpYxapl5GK9Mso5fplDHK9MtQZlTGLDMtY5VZlLHLrMo4ZTZl3DK7Ml6ZYxm/zKVMUOZeJizzKn/gKrEqQpVEFbFKuopUJVdFrlKsolSpVFGr1KtoVZpV9CqdKkaVfhWqjKqYVaZVrCqLKnaVVRWnyqaKW2VXxatyrOJXuVQJqtyrhFVe1Q+sElMRVBIqokpaRVLJqcgqRRVFpaKiqtRVNJWmiq7SUTFU+iqojFRMlamKpbJQsVVWKo7KRsVV2al4KkcVX+WiEqjcVUKVl/qBa8RqCDUSNcQa6RpSjVwNuUaxhlKjUkOtUa+h1WjW0Gt0ahg1+jWoMaph1pjWsGosatg1VjWcGpsabo1dDa/GsYZf41IjqHGvEdZ41T7wN7FvhG8S34jfpL+Rvsl9I39T/Eb5pvKN+k39G+2b5jf6N51vjG/63/DN6Bvzm+k31jeLb+xvVt8432y+cb/ZfeN9c/zG/+byTfDN/Zvwm9f3B9aIaQgaCQ1RI60haeQ0ZI2ihqJR0VA16hqaRlND1+hoGBp9DTRGGqbGVMPSWGjYGisNR2Oj4WrsNDyNo4avcdEINO4aocZL+8ANYg2EBokGYoN0A6lBroHcoNhAaVBpoDaoN9AaNBvoDToNjAb9BjQYNTAbTBtYDRYN7AarBk6DTQO3wa6B1+DYwG9waRA0uDcIG7waH7hFrIXQItFCbJFuIbXItZBbFFsoLSot1Bb1FlqLZgu9RaeF0aLfghajFmaLaQurxaKF3WLVwmmxaeG22LXwWhxb+C0uLYIW9xZhi1frA+vEdASdhI6ok9aRdHI6sk5RR9Gp6Kg6dR1Np6mj63R0DJ2+DjojHVNnqmPpLHRsnZWOo7PRcXV2Op7OUcfXuegEOnedUOelf+A2sTZCm0QbsU26jdQm10ZuU2yjtKm0UdvU22htmm30Np02Rpt+G9qM2phtpm2sNos2dptVG6fNpo3bZtfGa3Ns47e5tAna3NuEbV7tD9wl1kXokugidkl3kbrkushdil2ULpUuapd6F61Ls4vepdPF6NLvQpdRF7PLtIvVZdHF7rLq4nTZdHG77Lp4XY5d/C6XLkGXe5ewy6v7gQ1iBoJBwkA0SBtIBjkD2aBooBhUDFSDuoFm0DTQDToGhkHfAIORgWkwNbAMFga2wcrAMdgYuAY7A8/gaOAbXAwCg7tBaPAyPnCPWA+hR6KH2CPdQ+qR6yH3KPZQelR6qD3qPbQezR56j04Po0e/Bz1GPcwe0x5Wj0UPu8eqh9Nj08Ptsevh9Tj28HtcegQ97j3CHq/eBx4QGyAMSAwQB6QHSANyA+QBxQHKgMoAdUB9gDagOUAf0BlgDOgPYMBogDlgOsAasBhgD1gNcAZsBrgDdgO8AccB/oDLgGDAfUA44DX4wBD7f4uQ+F+TSf9vcOT+lwuK//celf+RTP1/WtD8P8h0/v8xff6/EZgwBQsWYMMKHNiACzvw4Ag+XCCAO4Tw+hyakSGxIcKQxBBxSHqINCQ3RB5SHKIMqQxRh9SHaEOaQ/QhnSHGkP4QhoyGmEOmQ6whiyH2kNUQZ8hmiDtkN8QbchziD7kMCYbch4RDXsMPPCY2RhiTGCOOSY+RxuTGyGOKY5QxlTHqmPoYbUxzjD6mM8YY0x/DmNEYc8x0jDVmMcYesxrjjNmMccfsxnhjjmP8MZcxwZj7mHDMa/yBTWImgknCRDRJm0gmORPZpGiimFRMVJO6iWbSNNFNOiaGSd/8/8sjE9NkamKZLExsk5WJY7IxcU12Jp7J0cQ3uZgEJneT0ORlfuAJsQnChMQEcUJ6gjQhN0GeUJygTKhMUCfUJ2gTmhP0CZ0JxoT+BCaMJpgTphOsCYsJ9oTVBGfCZoI7YTfBm3Cc4E+4TAgm3CeEE16TDzwjNkOYkZghzkjPkGbkZsgzijOUGZUZ6oz6DG1Gc4Y+ozPDmNGfwYzRDHPGdIY1YzHDnrGa4czYzHBn7GZ4M44z/BmXGcGM+4xwxmv2gS1iFoJFwkK0SFtIFjkL2aJooVhULFSLuoVm0bTQLToWhkXf+j/KIwvTYmphWSwsbIuVhWOxsXAtdhaexdHCt7hYBBZ3i9DiZX3gObE5wpzEHHFOeo40JzdHnlOco8ypzFHn1Odoc5pz9DmdOcac/hzmjOaYc6ZzrDmLOfac1RxnzmaOO2c3x5tznOPPucwJ5tznhHNe8w+8JLZEWJJYIi5JL5GW5JbIS4pLlCWVJeqS+hJtSXOJvqSzxFjSX8KS0RJzyXSJtWSxxF6yWuIs2Sxxl+yWeEuOS/wllyXBkvuScMlr+YFtYjaCTcJGtEnbSDY5G9mmaKPYVGxUm7qNZtO00W06NoZN3/6fFyMb02ZqY9ksbGyblY1js7FxbXY2ns3Rxre52AQ2d5vQ5mV/4B9iPwg/JH4Qf0j/IP2Q+0H+ofiD8kPlB/WH+g/aD80f9B86Pxg/9H/gh9EP5g/TH6wfFj/YP6x+cH7Y/OD+sPvB++H4g//D5Yfgh/sP4Q+vnw/8S+wX4ZfEL+Iv6V+kX3K/yL8Uf1F+qfyi/lL/Rful+Yv+S+cX45f+L/wy+sX8ZfqL9cviF/uX1S/OL5tf3F92v3i/HH/xf7n8Evxy/yX85fX7gR1iDoJDwkF0SDtIDjkH2aHooDhUHFSHuoPm0HTQHToOhkPf+R/KIwfTYepgOSwcbIeVg+OwcXAddg6ew9HBd7g4BA53h9Dh5XzgNbE1wprEGnFNeo20JrdGXlNco6yprFHX1Ndoa5pr9DWdNcaa/hrWjNaYa6ZrrDWLNfaa1RpnzWaNu2a3xltzXOOvuawJ1tzXhGte6w+8JbZF2JLYIm5Jb5G25LbIW4pblC2VLeqW+hZtS3OLvqWzxdjS38KW0RZzy3SLtWWxxd6y2uJs2Wxxt+y2eFuOW/wtly3BlvuWcMtr+4FdYi6CS8JFdEm7SC45F9ml6KK4VFxUl7qL5tJ00V06LoZL3/2/+UYupsvUxXJZuNguKxfHZePiuuxcPJeji+9ycQlc7i6hy8v9wH/E/hD+SPwh/pH+Q/oj94f8R/EP5Y/KH+of9T+0P5p/6H90/jD+6P/BH6M/zD+mf1h/LP6w/1j94fyx+cP9Y/eH98fxD/+Pyx/BH/c/wj9efx94T2yPsCexR9yT3iPtye2R9xT3KHsqe9Q99T3anuYefU9nj7Gnv4c9oz3mnukea89ij71ntcfZs9nj7tnt8fYc9/h7LnuCPfc94Z7X/gN7xDwEj4SH6JH2kDxyHrJH0UPxqHioHnUPzaPpoXt0PAyPvve/Xow8TI+ph+Wx8LA9Vh6Ox8bD9dh5eB5HD9/j4hF43D1Cj5f3gQ/EDggHEgfEA+kD0oHcAflA8YByoHJAPVA/oB1oHtAPdA4YB/oHODA6YB6YHrAOLA7YB1YHnAObA+6B3QHvwPGAf+ByIDhwPxAeeB0+8InYCeFE4oR4In1COpE7IZ8onlBOVE6oJ+ontBPNE/qJzgnjRP8EJ0YnzBPTE9aJxQn7xOqEc2Jzwj2xO+GdOJ7wT1xOBCfuJ8ITr9MH9on5CD4JH9En7SP55Hxkn6KP4lPxUX3qPppP00f36fgYPn3/f4cb+Zg+Ux/LZ+Fj+6x8HJ+Nj+uz8/F8jj6+z8Un8Ln7hD4v/wOfiZ0RziTOiGfSZ6QzuTPymeIZ5UzljHqmfkY70zyjn+mcMc70z3BmdMY8Mz1jnVmcsc+szjhnNmfcM7sz3pnjGf/M5Uxw5n4mPPM6f+ArsSvClcQV8Ur6inQld0W+UryiXKlcUa/Ur2hXmlf0K50rxpX+Fa6MrphXplesK4sr9pXVFefK5op7ZXfFu3K84l+5XAmu3K+EV17XDxwQCxACEgFiQDpACsgFyAHFACWgEqAG1AO0gGaAHtAJMAL6wf+iPAowA6YBVsAiwA5YBTgBmwA3YBfgBRwD/IBLQBBwDwgDXsEHvhG7IdxI3BBvpG9IN3I35BvFG8qNyg31Rv2GdqN5Q7/RuWHc6N/gxuiGeWN6w7qxuGHfWN1wbmxuuDd2N7wbxxv+jcuN4Mb9RnjjdfvAD2IPhAeJB+KD9APpQe6B/KD4QHlQeaA+qD/QHjQf6A86D4wH/Qc8GD0wH0wfWA8WD+wHqwfOg80D98Hugffg+MB/cHkQPLg/CB+8Hh84JBYihCRCxJB0iBSSC5FDiiFKSCVEDamHaCHNED2kE2KE9MP/18goxAyZhlghixA7ZBXihGxC3JBdiBdyDPFDLiFByD0kDHmFH/hJ7InwJPFEfJJ+Ij3JPZGfFJ8oTypP1Cf1J9qT5hP9SeeJ8aT/hCejJ+aT6RPryeKJ/WT1xHmyeeI+2T3xnhyf+E8uT4In9yfhk9fzA7+JvRHeJN6Ib9JvpDe5N/Kb4hvlTeWN+qb+RnvTfKO/6bwx3vTf8Gb0xnwzfWO9Wbyx36zeOG82b9w3uzfem+Mb/83lTfDm/iZ883rzD5k3AOReSK/fAAAAAElFTkSuQmCC";

function localDay(): string {
  const now = new Date();
  const two = (number: number) => number.toString().padStart(2, "0");
  return `${now.getFullYear().toString()}-${two(now.getMonth() + 1)}-${two(now.getDate())}`;
}

export async function runScenario(
  send: (
    method: string,
    path: string,
    options?: { body?: unknown; png?: Uint8Array<ArrayBuffer>; key?: string },
  ) => Promise<Response>,
): Promise<Answer[]> {
  const answers: Answer[] = [];
  const ids = new Map<string, string>();
  const days = new Set([new Date().toISOString().slice(0, 10), localDay()]);
  const plain = (value: unknown): unknown => {
    if (Array.isArray(value)) return value.map(plain);
    if (value !== null && typeof value === "object")
      return Object.fromEntries(
        Object.entries(value)
          .sort(([a], [b]) => a.localeCompare(b))
          .map(([name, item]) => [
            name,
            // Each side writes its cursors its own way.
            name === "nextCursor" && item !== null
              ? "more"
              : // Between starting and stopping here lies hardly a moment.
                name === "durationSeconds" && Number(item) < 3 && item !== null
                ? "a moment"
                : plain(item),
          ]),
      );
    if (typeof value !== "string") return value;
    if (days.has(value)) return "today";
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
    // The words of a refusal are for people; screens use its number and name.
    answers.push({
      step,
      status: response.status,
      body: response.ok ? plain(body) : (body.code ?? null),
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

  await changeBooks({ ask, at, entry, copyId: String(copy.id), key });
  await readBooks({ ask, at, copy, key });
  await spendTime({ ask, key });
  await writeNotes({ ask, key });
  await setGoals({ ask });
  return answers;
}

type Ask = (
  step: string,
  method: string,
  path: string,
  options?: { body?: unknown; png?: Uint8Array<ArrayBuffer>; key?: string },
) => Promise<Record<string, unknown>>;

const UNKNOWN = "01989d56-e1db-7d8f-8f38-4f4b5ec04de7";

/** Editing, places, archive and the orders of the shelf. */
async function changeBooks({
  ask,
  at,
  entry,
  copyId,
  key,
}: {
  readonly ask: Ask;
  readonly at: string;
  readonly entry: string;
  readonly copyId: string;
  readonly key: (index: number) => string;
}) {
  const edition = {
    expectedRevision: 1,
    title: " Işık Bahçesi, gözden geçirilmiş ",
    titleLanguage: "TR-tr",
    originalTitle: "The Garden of Light",
    originalTitleLanguage: "en",
    subtitle: "Bir deneme",
    isbn: "0-306-40615-2",
    authors: ["Ülkü Öztürk"],
    translators: [],
    publisher: "Çınar",
    publicationPlace: "İzmir",
    publicationYear: 2001,
    editionNumber: 3,
    editionStatement: "Genişletilmiş",
    pageCount: 333,
    seriesTitle: "Bahçeler",
    seriesNumber: "10",
    heightMillimetres: 195,
  };
  await ask("edit the book", "PUT", entry, { body: edition });
  await ask("edit it from an old page", "PUT", entry, { body: edition });
  const edit = (step: string, changes: object) =>
    ask(step, "PUT", entry, {
      body: { ...edition, expectedRevision: 2, ...changes },
    });
  await edit("an unknown language", { titleLanguage: "turkish-of-old" });
  await edit("the language of no title", { originalTitle: null });
  await edit("a number in no series", { seriesTitle: null });
  await edit("a printed book that lasts", { durationSeconds: 60 });
  await edit("a book as small as a stamp", { heightMillimetres: 19 });
  await edit("a year without a book", { publicationYear: 0 });
  await edit("seventeen authors", {
    authors: Array.from({ length: 17 }, (_, index) => `Yazar ${String(index)}`),
  });
  await edit("nothing changed, still a revision", {});
  await ask("edit an unknown book", "PUT", `${at}/catalog-entries/${UNKNOWN}`, {
    body: edition,
  });

  const place = (step: string, index: number, body: object) =>
    ask(step, "POST", `${at}/locations`, { body, key: key(index) });
  const room = await place("a room", 20, {
    name: " Salon ",
    type: "Room",
    description: "",
    sortOrder: 2,
  });
  await place("the room again", 20, {
    name: "Salon",
    type: "Room",
    description: null,
    sortOrder: 2,
  });
  await place("same key, other room", 20, { name: "Mutfak" });
  const shelf = await place("a shelf in it", 21, {
    name: "Üst raf",
    type: "Shelf",
    parentLocationId: room.id,
  });
  await place("a room before it", 22, { name: "Çalışma odası", sortOrder: 1 });
  await place("a shelf in nothing", 23, {
    name: "Raf",
    parentLocationId: UNKNOWN,
  });
  await place("a place without a name", 24, { name: " " });
  await place("a place with an empty kind", 25, { name: "Raf", type: "" });
  await ask("all places", "GET", `${at}/locations`);

  const copy = `${at}/copies/${copyId}`;
  const details = {
    expectedRevision: 1,
    locationId: shelf.id,
    binding: "HardcoverWithJacket",
    condition: " İyi ",
    acquiredOn: "2020-02-29",
    acquisitionSource: "Sahaf",
    note: "İki satır\nnot",
    hideFromPublic: true,
  };
  await ask("put the book on the shelf", "PUT", copy, { body: details });
  await ask("the same from an old page", "PUT", copy, { body: details });
  await ask("nothing changed, no revision", "PUT", copy, {
    body: { ...details, expectedRevision: 2 },
  });
  await ask("no word about binding keeps it", "PUT", copy, {
    body: { expectedRevision: 2 },
  });
  await ask("an empty binding clears it", "PUT", copy, {
    body: { expectedRevision: 3, binding: "", locationId: shelf.id },
  });
  await ask("an unknown binding", "PUT", copy, {
    body: { expectedRevision: 4, binding: "Silk" },
  });
  await ask("an unknown place", "PUT", copy, {
    body: { expectedRevision: 4, locationId: UNKNOWN },
  });
  const state = (step: string, what: string, expectedRevision: number) =>
    ask(step, "POST", `${copy}/${what}`, { body: { expectedRevision } });
  await state("archive from an old page", "archive", 1);
  await state("restore what is not archived", "restore", 4);
  await state("archive it", "archive", 4);
  await state("archive it twice", "archive", 5);
  await ask("edit an archived copy", "PUT", copy, {
    body: { expectedRevision: 5, condition: "Kötü" },
  });
  await ask(
    "the archive with a book",
    "GET",
    `${at}/books?limit=50&state=Archived&sort=Title`,
  );
  await state("restore it", "restore", 5);

  const design = (step: string, index: number, body: object, revision = 3) =>
    ask(
      step,
      "PUT",
      `${entry}/cover/design?expectedRevision=${revision.toString()}`,
      { body, key: key(index) },
    );
  await design("a drawn cover", 30, { design: "band:12" });
  await design("the same again", 30, { design: "band:12" });
  await design("an unknown drawing", 31, { design: "band:16" }, 4);
  await design("a drawing from an old page", 32, { design: null });
  await ask("the page with its new look", "GET", copy);

  const more = [
    { title: "zebra", authors: ["Ali Çelik"], publicationYear: 1950 },
    { title: "Ağaç", authors: ["Zeynep Ak"], publisher: "ada" },
    { title: "Agac 2", authors: ["Ak"], seriesTitle: "Bahçeler" },
    { title: "Ada", seriesTitle: "bahceler", seriesNumber: "9b" },
    { title: "Ada", publisher: "Çınar", publicationYear: 2001 },
    { title: "'Alıntı'", authors: ["İnci Öz", "Ali Çelik"] },
    {
      title: "Sesli",
      format: "Audiobook",
      copyMedium: "Digital",
      durationSeconds: 3600,
    },
  ];
  for (const [index, book] of more.entries())
    await ask(`one more book, ${book.title}`, "POST", `${at}/books`, {
      body: {
        format: "Print",
        copyMedium: "Physical",
        hideFromPublic: false,
        ...book,
      },
      key: key(40 + index),
    });
  await ask("a recording on a shelf", "POST", `${at}/books`, {
    body: {
      title: "Sesli",
      format: "Audiobook",
      copyMedium: "Digital",
      hideFromPublic: false,
      locationId: shelf.id,
    },
    key: key(50),
  });
  for (const sort of [
    "Newest",
    "Title",
    "Author",
    "Publisher",
    "Year",
    "Series",
  ]) {
    const path = `${at}/books?limit=4&state=Active&sort=${sort}`;
    const first = await ask(`by ${sort}, the first page`, "GET", path);
    const cursor = encodeURIComponent(String(first.nextCursor));
    const second = await ask(
      `by ${sort}, the second page`,
      "GET",
      `${path}&cursor=${cursor}`,
    );
    await ask(
      `by ${sort}, the last page`,
      "GET",
      `${path}&cursor=${encodeURIComponent(String(second.nextCursor))}`,
    );
  }
  await ask("an unknown order", "GET", `${at}/books?sort=Colour`);
  await ask("an unknown state", "GET", `${at}/books?state=Lost`);
  await ask("too many at once", "GET", `${at}/books?limit=51`);
  await ask("a made-up cursor", "GET", `${at}/books?sort=Title&cursor=abc`);
}

/** Reading, ratings, the list of books to read, and searching. */
async function readBooks({
  ask,
  at,
  copy,
  key,
}: {
  readonly ask: Ask;
  readonly at: string;
  readonly copy: Record<string, unknown>;
  readonly key: (index: number) => string;
}) {
  const { items: shelf } = (await ask(
    "the shelf to read from",
    "GET",
    `${at}/books?limit=50&sort=Title`,
  )) as unknown as {
    items: {
      id: string;
      title: string;
      workId: string;
      catalogEntryId: string;
    }[];
  };
  const bookCalled = (title: string) => {
    const book = shelf.find((item) => item.title === title);
    if (book === undefined) throw new Error(`There is no ${title}.`);
    return book;
  };
  const zebra = bookCalled("zebra");
  const tree = bookCalled("Ağaç");
  const quote = bookCalled("'Alıntı'");
  const garden = shelf.find((item) => item.id === copy.id) ?? zebra;
  const targetOf = (book: typeof zebra) => ({
    targetKind: "LibraryCatalogEntry",
    targetId: book.catalogEntryId,
  });

  const wants = (step: string, index: number, body: object) =>
    ask(step, "POST", "/to-read/entries", { body, key: key(index) });
  await ask("nothing to read yet", "GET", "/to-read");
  const first = await wants("want to read a book", 60, {
    ...targetOf(zebra),
    note: " Yazın \r\n okunacak ",
  });
  await wants("want it again", 60, {
    ...targetOf(zebra),
    note: "Yazın \n okunacak",
  });
  await wants("same key, other book", 60, targetOf(tree));
  await wants("want it with another key", 61, targetOf(zebra));
  const typed = await wants("want a book by its name", 62, {
    title: " AGAC ",
    author: "zeynep",
  });
  await wants("want a book without a name", 63, { title: " " });
  await wants("want both ways at once", 64, {
    ...targetOf(tree),
    title: "Ağaç",
  });
  await wants("want an unknown book", 65, {
    targetKind: "LibraryCatalogEntry",
    targetId: UNKNOWN,
  });
  const third = await wants("want a third", 66, targetOf(quote));
  const idOf = (change: Record<string, unknown>) =>
    (change.entry as { id: string } | undefined)?.id ?? UNKNOWN;
  const on = (change: Record<string, unknown>) =>
    `/to-read/entries/${idOf(change)}`;
  await ask("the list", "GET", "/to-read");
  await ask("move the third to the top", "PUT", `${on(third)}/position`, {
    body: { expectedListRevision: 4, afterEntryId: null },
  });
  await ask("the same move again", "PUT", `${on(third)}/position`, {
    body: { expectedListRevision: 4, afterEntryId: null },
  });
  await ask("a move from an old page", "PUT", `${on(first)}/position`, {
    body: { expectedListRevision: 4, afterEntryId: null },
  });
  await ask("behind itself", "PUT", `${on(first)}/position`, {
    body: { expectedListRevision: 5, afterEntryId: idOf(first) },
  });
  await ask("change the note", "PUT", `${on(first)}/note`, {
    body: { expectedRevision: 1, note: "Kışın" },
  });
  await ask("the same note again", "PUT", `${on(first)}/note`, {
    body: { expectedRevision: 1, note: "Kışın" },
  });
  await ask("a note from an old page", "PUT", `${on(first)}/note`, {
    body: { expectedRevision: 1, note: "Baharda" },
  });
  await ask("a note that is too long", "PUT", `${on(first)}/note`, {
    body: { expectedRevision: 2, note: "a".repeat(501) },
  });
  await ask("that is not the book", "POST", `${on(typed)}/decline-match`, {
    body: { workId: tree.workId },
  });
  await ask("it is the book after all", "PUT", `${on(typed)}/book`, {
    body: { expectedRevision: 2, ...targetOf(tree) },
  });
  await ask("connected twice", "PUT", `${on(typed)}/book`, {
    body: { expectedRevision: 3, ...targetOf(tree) },
  });
  await ask("connected to another", "PUT", `${on(typed)}/book`, {
    body: { expectedRevision: 3, ...targetOf(garden) },
  });
  await ask("take one off", "POST", `${on(first)}/remove`, {
    body: { expectedRevision: 2 },
  });
  await ask("take it off twice", "POST", `${on(first)}/remove`, {
    body: { expectedRevision: 2 },
  });
  await ask("a note on what is gone", "PUT", `${on(first)}/note`, {
    body: { expectedRevision: 3, note: "?" },
  });
  await ask("put it back", "POST", `${on(first)}/restore`);
  await ask("an unknown entry", "POST", `/to-read/entries/${UNKNOWN}/restore`);
  await ask("the list after all that", "GET", "/to-read");

  const start = (step: string, body: object) =>
    ask(step, "POST", "/readings", { body });
  const attemptOf = (reading: Record<string, unknown>) => {
    const [attempt] = (reading.attempts ?? []) as { id: string }[];
    return `/reading-attempts/${attempt?.id ?? UNKNOWN}`;
  };
  const stateOf = (step: string, book: typeof zebra) =>
    ask(step, "GET", `/reading-states?workIds=${book.workId}`);
  await ask("nothing read yet", "GET", "/readings?limit=20");
  await stateOf("no state yet", zebra);
  await ask("states of nothing", "GET", "/reading-states?workIds=");
  const reading = await start("start a book", {
    ...targetOf(zebra),
    copyId: zebra.id,
  });
  await start("start it twice", targetOf(zebra));
  await start("start with an end", {
    ...targetOf(tree),
    finishedYear: 2020,
  });
  await start("start with another copy", {
    ...targetOf(tree),
    copyId: zebra.id,
  });
  await start("start tomorrow", {
    ...targetOf(tree),
    startedOn: "2999-01-01",
  });
  await start("start an unknown book", {
    targetKind: "LibraryCatalogEntry",
    targetId: UNKNOWN,
  });
  await start("start from the shared catalogue", {
    targetKind: "SharedEdition",
    targetId: UNKNOWN,
  });
  await ask("the list knows it is being read", "GET", "/to-read");
  const attempt = attemptOf(reading);
  const progress = (step: string, expectedRevision: number, body: object) =>
    ask(step, "POST", `${attempt}/progress`, {
      body: { expectedRevision, ...body },
    });
  await progress("page 12", 1, { unit: "Page", value: 12 });
  await progress("page 12 from an old page", 1, { unit: "Page", value: 12 });
  await progress("half of it", 2, {
    unit: "Percent",
    value: 50.125,
    occurredAt: "2026-06-01T10:00:00Z",
  });
  await progress("at the hour of a town", 3, {
    unit: "Page",
    value: 60,
    occurredAt: "2026-06-01T10:00:00+03:00",
  });
  await progress("half a page", 3, { unit: "Page", value: 1.5 });
  await progress("more than all", 3, { unit: "Percent", value: 101 });
  await progress("in a unit nobody knows", 3, { unit: "Chapter", value: 1 });
  await progress("in the future", 3, {
    unit: "Page",
    value: 20,
    occurredAt: "2999-01-01T00:00:00Z",
  });
  const sync = (step: string, index: number, body: object) =>
    ask(step, "PUT", `/sync/operations/${key(index)}/reading-progress`, {
      body: {
        readingAttemptId: attempt.split("/").at(-1),
        unit: "Page",
        value: 40,
        observedAt: null,
        ...body,
      },
    });
  await sync("progress that waited", 70, { expectedRevision: 3 });
  await sync("the same once more", 70, { expectedRevision: 3 });
  await sync("same number, other page", 70, { expectedRevision: 3, value: 41 });
  await sync("progress that waited too long", 71, { expectedRevision: 3 });
  await sync("progress of no reading", 72, {
    expectedRevision: 1,
    readingAttemptId: UNKNOWN,
  });
  await sync("progress below nothing", 73, { expectedRevision: 4, value: -1 });
  const status = (
    step: string,
    expectedRevision: number,
    value: string,
    finishedOn?: string,
    of = attempt,
  ) =>
    ask(step, "PUT", `${of}/status`, {
      body: {
        expectedRevision,
        status: value,
        ...(finishedOn === undefined ? {} : { finishedOn }),
      },
    });
  await status("pause", 4, "Paused");
  await status("pause twice", 5, "Paused");
  await ask("what is being read", "GET", "/readings?limit=20");
  await stateOf("a paused book", zebra);
  await status("finished before it began", 5, "Completed", "1999-01-01");
  await status("finish", 5, "Completed");
  await status("finish twice", 6, "Completed");
  await ask("the list let it go", "GET", "/to-read");
  await ask("but remembers it", "GET", "/to-read/works");
  await stateOf("a finished book", zebra);
  const one = `/readings/${String(reading.id)}`;
  await ask("the page of the reading", "GET", one);
  await ask("an unknown reading", "GET", `/readings/${UNKNOWN}`);
  const correct = (step: string, expectedRevision: number, body: object) =>
    ask(step, "POST", `${attempt}/history`, {
      body: {
        expectedRevision,
        status: "Completed",
        startedOn: null,
        finishedOn: null,
        ...body,
      },
    });
  await correct("only the year is known", 6, { finishedYear: 2019 });
  await correct("a day and a year", 7, {
    finishedOn: "2019-05-05",
    finishedYear: 2019,
  });
  await correct("before books had years", 7, { finishedYear: 1899 });
  await correct("back to reading this way", 7, { status: "Reading" });
  await correct("given up instead", 7, {
    status: "Abandoned",
    startedOn: "2019-05-01",
    finishedOn: "2019-05-05",
  });
  const mutate = (
    step: string,
    what: string,
    expectedRevision: number,
    of = attempt,
  ) => ask(step, "POST", `${of}/${what}`, { body: { expectedRevision } });
  const again = await start("read it again", targetOf(zebra));
  await mutate("reopen beside an open one", "reopen", 8);
  await mutate("away with the new one", "trash", 1, attemptOf(again));
  await mutate("away with it twice", "trash", 2, attemptOf(again));
  await mutate("reopen the old one", "reopen", 8);
  await mutate("the new one back beside it", "restore", 2, attemptOf(again));
  await mutate("reopen what is open", "reopen", 9);
  await ask("the reading after all that", "GET", one);
  await start("read long ago", {
    ...targetOf(tree),
    status: "Completed",
    finishedYear: 2010,
  });
  await start("read some day", { ...targetOf(tree), status: "Completed" });
  await start("read in two thousand", {
    ...targetOf(quote),
    status: "Completed",
    startedOn: "2000-01-01",
    finishedOn: "2000-02-01",
  });
  const readings = await ask(
    "all readings, first page",
    "GET",
    "/readings?limit=2",
  );
  await ask(
    "all readings, second page",
    "GET",
    `/readings?limit=2&cursor=${encodeURIComponent(String(readings.nextCursor))}`,
  );

  const rate = (step: string, book: string, body: object) =>
    ask(step, "PUT", `/work-ratings/${book}`, { body });
  await rate("four and three quarters", zebra.workId, { stars: 4.75 });
  await rate("the same rating again", zebra.workId, { stars: 4.75 });
  await rate("another without having looked", zebra.workId, { stars: 5 });
  await rate("another", zebra.workId, { stars: 0.25, expectedRevision: 1 });
  await rate("a third of a star", zebra.workId, {
    stars: 0.33,
    expectedRevision: 2,
  });
  await rate("no star", zebra.workId, { stars: 0, expectedRevision: 2 });
  await rate("six stars", zebra.workId, { stars: 6, expectedRevision: 2 });
  await rate("an unknown work", UNKNOWN, { stars: 3 });
  await rate("a book that was never read", garden.workId, { stars: 3.5 });
  await stateOf("rated but not read", garden);
  await ask("the rated reading", "GET", one);
  const unrate = (step: string, book: string, revision: number) =>
    ask(
      step,
      "DELETE",
      `/work-ratings/${book}?expectedRevision=${revision.toString()}`,
    );
  await unrate("take a rating away from an old page", zebra.workId, 1);
  await unrate("take it away", zebra.workId, 2);
  await unrate("take it away twice", zebra.workId, 2);

  const search = (step: string, query: string) =>
    ask(step, "GET", `/search/books?${query}`);
  const find = (words: string, more = "") =>
    search(`find ${words}${more}`, `query=${encodeURIComponent(words)}${more}`);
  await find("IŞIK");
  await find("agac");
  await find("Öztürk, ülkü");
  await find("garden light");
  await find("celik ali", "&sort=title");
  await find("0306406152");
  await find("9780306406157");
  await find("ışık zebra");
  await find("%_");
  await find("a");
  await search("every book by title", "sort=title&limit=3");
  await search("finished books", "readingStatus=Completed");
  await search("not begun or paused", "readingStatus=NotStarted,Paused");
  await search("a made-up status", "readingStatus=Lost");
  await search("in the archive", "state=Archived");
  await search("in an unknown place", `locationId=${UNKNOWN}`);
  await search("no library", "libraryId=abc");
  const suggest = (kind: string, query: string) =>
    ask(
      `suggest ${kind} for ${query}`,
      "GET",
      `/search/metadata-suggestions?kind=${kind}&query=${encodeURIComponent(query)}`,
    );
  await suggest("authors", "al");
  await suggest("authors", "ul");
  await suggest("publishers", "ci");
  await suggest("translators", "bi");
  await suggest("authors", "a");
  await suggest("colours", "ab");
}

/** The timer, and sessions written down afterwards. */
async function spendTime({
  ask,
  key,
}: {
  readonly ask: Ask;
  readonly key: (index: number) => string;
}) {
  const sessions = "/reading-sessions";
  const { items: readings } = (await ask(
    "what there is to read",
    "GET",
    "/readings?limit=20",
  )) as unknown as { items: { id: string }[] };
  const reading = readings[0]?.id ?? UNKNOWN;
  const other = readings[1]?.id ?? UNKNOWN;
  const zone = { timeZoneId: "UTC", utcOffsetMinutes: 0 };
  const post = (step: string, path: string, body: object) =>
    ask(step, "POST", `${sessions}${path}`, { body });

  await ask("no session yet", "GET", sessions);
  await ask(
    "sessions of no reading",
    "GET",
    `${sessions}?readingId=${UNKNOWN}`,
  );
  await ask("too many sessions", "GET", `${sessions}?limit=51`);
  await post("a timer for no reading", "", { readingId: UNKNOWN, ...zone });
  await post("a timer on the moon", "", {
    readingId: reading,
    timeZoneId: "Moon/Crater",
    utcOffsetMinutes: 0,
  });
  await post("a timer with a wrong clock", "", {
    readingId: reading,
    timeZoneId: "Europe/Istanbul",
    utcOffsetMinutes: 120,
  });
  const timer = await post("start the timer", "", {
    readingId: reading,
    timeZoneId: "Europe/Istanbul",
    utcOffsetMinutes: 180,
    note: "  Metroda \r\n ",
  });
  await post("start another", "", { readingId: other, ...zone });
  await ask("the timer runs", "GET", `${sessions}?readingId=${other}`);
  const run = `/${String(timer.id)}`;
  await post("trash what runs", `${run}/trash`, { expectedRevision: 1 });
  await post("stop from an old page", `${run}/stop`, { expectedRevision: 7 });
  await post("stop with too long a note", `${run}/stop`, {
    expectedRevision: 1,
    note: "a".repeat(2001),
  });
  await post("stop", `${run}/stop`, { expectedRevision: 1, note: "Bitti" });
  await post("stop twice", `${run}/stop`, { expectedRevision: 2 });
  await post("stop nothing", `/${UNKNOWN}/stop`, { expectedRevision: 1 });

  const evening = (hour: number, minute = 0) =>
    `2026-08-01T${hour.toString().padStart(2, "0")}:${minute.toString().padStart(2, "0")}:00Z`;
  const entry = (from: string, to: string, more: object = {}) => ({
    readingId: reading,
    startedAt: from,
    endedAt: to,
    ...zone,
    ...more,
  });
  const record = (step: string, index: number, body: object) =>
    post(step, "/completed", { sessionId: key(index), ...body });
  await record(
    "an evening",
    80,
    entry(evening(17), evening(18), { note: " " }),
  );
  await record("the evening again", 80, entry(evening(19), evening(20)));
  await record("beside it", 81, entry(evening(17, 30), evening(17, 40)));
  await record(
    "a day without hours",
    82,
    entry(evening(0), evening(1), { timesKnown: false }),
  );
  await record("for no book", 83, {
    ...entry(evening(20), evening(21)),
    readingId: null,
  });
  await record("backwards", 84, entry(evening(20), evening(19)));
  await record("tomorrow", 84, entry(evening(20), "2999-01-01T00:00:00Z"));
  await ask("the first page of days", "GET", `${sessions}?limit=2`);
  await ask("days of one book", "GET", `${sessions}?readingId=${reading}`);
  const one = `/${key(80)}`;
  const correct = (step: string, expectedRevision: number, body: object) =>
    ask(step, "PUT", `${sessions}${one}`, {
      body: { expectedRevision, ...body },
    });
  await correct("another hour", 1, entry(evening(15), evening(16)));
  await correct("from an old page", 1, entry(evening(15), evening(16)));
  await correct("of no reading", 2, {
    ...entry(evening(15), evening(16)),
    readingId: UNKNOWN,
  });
  await post("away with it", `${one}/trash`, { expectedRevision: 2 });
  await correct("correct what is away", 3, entry(evening(1), evening(2)));
  await post("away twice", `${one}/trash`, { expectedRevision: 3 });
  await ask("what is away", "GET", `${sessions}?trashed=true`);
  await post("bring it back", `${one}/restore`, { expectedRevision: 3 });
  await post("bring it back twice", `${one}/restore`, { expectedRevision: 4 });
}

/** Quotes and the reader's own words. */
async function writeNotes({
  ask,
  key,
}: {
  readonly ask: Ask;
  readonly key: (index: number) => string;
}) {
  const { items: readings } = (await ask(
    "what there is to write about",
    "GET",
    "/readings?limit=20",
  )) as unknown as { items: { workId: string }[] };
  const workId = readings[0]?.workId ?? UNKNOWN;
  const other = readings[1]?.workId ?? UNKNOWN;
  const write = (step: string, index: number, body: object) =>
    ask(step, "PUT", `/reading-notes/${key(index)}`, {
      body: { workId, ...body },
    });
  const remove = (step: string, index: number, expectedRevision: number) =>
    ask(
      step,
      "DELETE",
      `/reading-notes/${key(index)}?expectedRevision=${expectedRevision.toString()}`,
    );
  const ofBook = (step: string, work = workId) =>
    ask(step, "GET", `/works/${work}/reading-notes`);
  const find = (step: string, query: string) =>
    ask(step, "GET", `/reading-notes?${query}`);

  await ofBook("no note yet");
  await find("no note at all", "limit=20");
  const quote = { quote: "  İlk\r\ncümle ", page: 12 };
  await write("write a quote", 90, quote);
  await write("write it again", 90, quote);
  await write("write over it", 90, { text: "Başka" });
  await write("change it from an old page", 90, {
    text: "Başka",
    expectedRevision: 7,
  });
  await write("change it", 90, {
    ...quote,
    text: " Çok güzel. ",
    expectedRevision: 1,
  });
  await write("say the same from an old page", 90, {
    ...quote,
    text: "Çok güzel.",
    expectedRevision: 1,
  });
  await write("move it to another book", 90, {
    ...quote,
    workId: other,
    expectedRevision: 2,
  });
  await write("a page alone", 91, { page: 3, text: " \n " });
  await write("no such page", 91, { text: "Bir", page: 0 });
  await write("too long a quote", 91, { quote: "a".repeat(5001) });
  await write("about no book", 91, { workId: UNKNOWN, text: "Bir" });
  await write("change what is not there", 91, {
    text: "Bir",
    expectedRevision: 1,
  });
  await write("a thought without a page", 91, { text: "ışık ve gölge" });
  await write("an earlier page", 92, { quote: "Başlangıç", page: 3 });
  await write("about another book", 93, { workId: other, text: "İLK izlenim" });
  await ofBook("the notes of a book in its order");
  await ofBook("the notes of no book", UNKNOWN);
  await find("every note", "limit=20");
  await find("the first page of notes", "limit=2");
  await find("notes with a word", "query=ILK");
  await find("notes with two words", "query=g%C3%BCzel%20cumle");
  await find("notes with words nobody wrote", "query=zebra");
  await find("too many notes", "limit=51");
  await find("too long a question", `query=${"a".repeat(101)}`);
  await remove("remove it from an old page", 90, 1);
  await remove("remove it", 90, 2);
  await remove("remove it twice", 90, 2);
  await remove("remove it from no page", 91, 0);
  await ofBook("what is left");
}

/** How many books in a year. The years are past ones, so that they stay equal. */
async function setGoals({ ask }: { readonly ask: Ask }) {
  const read = (step: string, year: number) =>
    ask(step, "GET", `/reading-goals/${year.toString()}`);
  const set = (step: string, year: number, body: object) =>
    ask(step, "PUT", `/reading-goals/${year.toString()}`, { body });
  const remove = (step: string, year: number, expectedRevision: number) =>
    ask(
      step,
      "DELETE",
      `/reading-goals/${year.toString()}?expectedRevision=${expectedRevision.toString()}`,
    );
  const { items: readings } = (await ask(
    "what was read",
    "GET",
    "/readings?limit=20",
  )) as unknown as {
    items: {
      currentAttempt: object | null;
      book: { catalogEntryId: string } | null;
    }[];
  };
  const targetId = readings.find(
    ({ currentAttempt, book }) => currentAttempt === null && book !== null,
  )?.book?.catalogEntryId;
  const finish = async (step: string, body: object) => {
    const { attempts } = (await ask(step, "POST", "/readings", {
      body: {
        targetKind: "LibraryCatalogEntry",
        targetId,
        status: "Completed",
        ...body,
      },
    })) as unknown as { attempts?: { id: string; revision: number }[] };
    return attempts?.[0];
  };
  await read("no book in a year", 2020);
  await finish("read on a day", { finishedOn: "2020-12-31" });
  await finish("read again in that year", { finishedYear: 2020 });
  await finish("read some time", {});
  const last = await finish("read on the first day of the next", {
    finishedOn: "2021-01-01",
  });
  await read("two books in a year", 2020);
  await read("one book in the next", 2021);
  await ask(
    "delete that reading",
    "POST",
    `/reading-attempts/${last?.id ?? UNKNOWN}/trash`,
    { body: { expectedRevision: last?.revision } },
  );
  await read("none any more", 2021);
  await read("a year too early", 1899);
  await read("a year too late", 9999);
  await set("set a goal", 2020, { targetBooks: 12 });
  await set("set it again", 2020, { targetBooks: 12 });
  await set("set it from an old page", 2020, {
    targetBooks: 24,
    expectedRevision: 7,
  });
  await set("set another one over it", 2020, { targetBooks: 24 });
  await set("change the goal", 2020, { targetBooks: 24, expectedRevision: 1 });
  await set("no book at all", 2020, { targetBooks: 0 });
  await set("too many books", 2020, { targetBooks: 1001 });
  await set("a goal too late", 9999, { targetBooks: 12 });
  await read("the goal", 2020);
  await remove("remove the goal from an old page", 2020, 1);
  await remove("remove the goal", 2020, 2);
  await remove("remove the goal twice", 2020, 2);
  await read("no goal any more", 2020);
  await set("a goal that stays", 2021, { targetBooks: 30 });
}
