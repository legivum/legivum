import { expect, it } from "vitest";

import { readGoodreads } from "./goodreads";
import { decodeText } from "./textFile";

// The columns of a real export; every book here is invented or put together.
const header =
  "Book Id,Title,Author,Author l-f,Additional Authors,ISBN,ISBN13,My Rating,Average Rating,Publisher,Binding,Number of Pages,Year Published,Original Publication Year,Date Read,Date Added,Bookshelves,Bookshelves with positions,Exclusive Shelf,My Review,Spoiler,Private Notes,Read Count,Owned Copies";
const columns = header.split(",");

function row(values: Record<string, string>): string {
  return columns
    .map((name) => `"${(values[name] ?? "").replaceAll('"', '""')}"`)
    .join(",");
}
const read = (...rows: readonly Record<string, string>[]) =>
  readGoodreads([header, ...rows.map(row)].join("\n"));
const one = (values: Record<string, string>) =>
  read({
    "Book Id": "1",
    Title: "Kitap",
    Author: "Yazar",
    "Exclusive Shelf": "read",
    ...values,
  })?.books[0];

it("reads a line exactly as Goodreads writes it", () => {
  const list = readGoodreads(
    `${header}\n42,Gideon the Ninth (The Locked Tomb #1),Tamsyn  Muir,"Muir, Tamsyn",,"=""1250313198""","=""9781250313195""",3,4.20,Tor,Hardcover,448,2019,2019,2020/10/25,2020/10/21,"horror, lesbian-space","horror (#4), lesbian-space (#2)",read,"Good.<br/><br/>A &amp; B, <b>bold</b>",,mine,2,0\n`,
  );
  expect(list?.unreadable).toEqual([]);
  expect(list?.books).toEqual([
    {
      sourceId: "42",
      line: 2,
      title: "Gideon the Ninth",
      authors: ["Tamsyn Muir"],
      otherContributors: [],
      isbn: "9781250313195",
      publisher: "Tor",
      publicationYear: 2019,
      pageCount: 448,
      seriesTitle: "The Locked Tomb",
      seriesNumber: "1",
      format: "Print",
      copyMedium: "Physical",
      binding: "Hardcover",
      status: "Finished",
      isOwned: false,
      finishedOn: "2020-10-25",
      finishedYear: null,
      stars: 3,
      starsInFile: null,
      notes: ["Good.\n\nA & B, bold", "mine"],
      shelves: ["horror", "lesbian-space"],
      toReadPosition: null,
      leftOut: [],
    },
  ]);
});

it("keeps Turkish letters, commas, quotes and line breaks", () => {
  const list = read(
    {
      "Book Id": "1",
      Title: 'İnce Memed, "Çukurova" ığüşöç',
      Author: "Yaşar Kemal",
      "Exclusive Shelf": "read",
      "My Review": "İlk satır,\nikinci satır",
    },
    {
      "Book Id": "2",
      Title: "Sonraki",
      Author: "",
      "Exclusive Shelf": "to-read",
      "Bookshelves with positions": "to-read (#17), roman (#3)",
    },
  );
  expect(list?.books[0]?.title).toBe('İnce Memed, "Çukurova" ığüşöç');
  expect(list?.books[0]?.notes).toEqual(["İlk satır,\nikinci satır"]);
  // The review took two lines of the file.
  expect(list?.books[1]).toMatchObject({
    line: 4,
    authors: [],
    status: "ToRead",
    toReadPosition: 17,
    isbn: null,
    finishedOn: null,
  });
});

it("never invents a date", () => {
  const day = (text: string) => {
    const book = one({ "Date Read": text });
    return [book?.finishedOn, book?.finishedYear, book?.leftOut];
  };
  expect(day("")).toEqual([null, null, []]);
  expect(day("2024/05/17")).toEqual(["2024-05-17", null, []]);
  expect(day("17.05.2024")).toEqual(["2024-05-17", null, []]);
  expect(day("2019")).toEqual([null, 2019, []]);
  expect(day("2019/03")).toEqual([null, 2019, []]);
  // How Goodreads writes a year without a day.
  expect(day("2015/01/01")).toEqual([null, 2015, []]);
  expect(day("2015/01/02")).toEqual(["2015-01-02", null, []]);
  for (const unclear of ["5/7/2024", "2024/02/31", "2999/01/01", "geçen yaz"])
    expect(day(unclear)).toEqual([null, null, ["date"]]);
  // Added, but not finished: the date added is not the date read.
  expect(one({ "Date Added": "2024/01/02" })?.finishedOn).toBeNull();
  expect(
    one({ "Exclusive Shelf": "currently-reading", "Date Read": "2020/01/01" }),
  ).toMatchObject({ status: "Reading", finishedOn: null });
});

it("keeps half stars and says when it rounds a quarter", () => {
  const rating = (text: string) => {
    const book = one({ "My Rating": text });
    return [book?.stars, book?.starsInFile, book?.leftOut];
  };
  expect(rating("0")).toEqual([null, null, []]);
  expect(rating("")).toEqual([null, null, []]);
  expect(rating("4.0")).toEqual([4, null, []]);
  expect(rating("3.5")).toEqual([3.5, null, []]);
  expect(rating("3,5")).toEqual([3.5, null, []]);
  expect(rating("3.25")).toEqual([3.5, 3.25, []]);
  expect(rating("3.75")).toEqual([4, 3.75, []]);
  expect(rating("4.75")).toEqual([5, 4.75, []]);
  expect(rating("0.25")).toEqual([0.5, 0.25, []]);
  for (const unclear of ["6", "-1", "çok iyi"])
    expect(rating(unclear)).toEqual([null, null, ["stars"]]);
});

it("knows a book that was set aside, and one without an author", () => {
  expect(
    one({
      "Exclusive Shelf": "did-not-finish",
      Bookshelves: "did-not-finish, bilim-kurgu",
      "Date Read": "2020/03/04",
    }),
  ).toMatchObject({
    status: "Abandoned",
    shelves: ["bilim-kurgu"],
    finishedOn: "2020-03-04",
  });
  expect(
    one({ Author: "Unknown Author", "Additional Authors": "Unknown Author" }),
  ).toMatchObject({ authors: [], otherContributors: [] });
});

it("reads an export as Goodreads makes it at the end of 2026", () => {
  // Without an average rating, and with decimals in the reader's own.
  const text = [
    "Book Id,Title,Author,Author l-f,Additional Authors,ISBN,ISBN13,My Rating,Publisher,Binding,Number of Pages,Year Published,Original Publication Year,Date Read,Date Added,Bookshelves,Bookshelves with positions,Exclusive Shelf,My Review,Spoiler,Private Notes,Read Count,Owned Copies",
    '71,"Uydurma Kitap 2 (Uydurma Dizi, #2)",Unknown Author,"Author, Unknown",,"=""0441478123""","=""9780441478120""",4.25,Yayınevi,Kindle Edition,,,,2015/01/01,2026/12/28,,,read,"Virgüllü, ""tırnaklı"" yorum",,,1,1',
  ].join("\n");
  expect(readGoodreads(text)?.books[0]).toMatchObject({
    title: "Uydurma Kitap 2",
    seriesNumber: "2",
    authors: [],
    // The longer number is wrong, the shorter one is not.
    isbn: "0441478123",
    stars: 4.5,
    starsInFile: 4.25,
    format: "EBook",
    pageCount: null,
    finishedOn: null,
    finishedYear: 2015,
    isOwned: true,
    notes: ['Virgüllü, "tırnaklı" yorum'],
    leftOut: [],
  });
});

it("takes only a valid ISBN and says when it leaves one out", () => {
  expect(one({ ISBN: '="080442957X"', ISBN13: '=""' })?.isbn).toBe(
    "080442957X",
  );
  expect(one({ ISBN13: '="9781250313190"' })).toMatchObject({
    isbn: null,
    leftOut: ["isbn"],
  });
  expect(one({ ISBN: '=""', ISBN13: '=""' })).toMatchObject({
    isbn: null,
    leftOut: [],
  });
});

it("tells formats, stars, owned books and own shelves apart", () => {
  expect(one({ Binding: "Kindle Edition" })).toMatchObject({
    format: "EBook",
    copyMedium: "Digital",
    binding: null,
  });
  expect(one({ Binding: "Audio CD" })).toMatchObject({
    format: "Audiobook",
    copyMedium: "Physical",
  });
  expect(one({ Binding: "Audible Audio" })?.copyMedium).toBe("Digital");
  expect(one({ Binding: "Mass Market Paperback" })?.binding).toBe("Paperback");
  expect(one({ Binding: "Unknown Binding" })).toMatchObject({
    format: "Print",
    binding: null,
  });
  expect(one({ "My Rating": "0", "Owned Copies": "1" })).toMatchObject({
    stars: null,
    isOwned: true,
  });
  expect(
    one({ "Exclusive Shelf": "yarım-kaldı", Bookshelves: "yarım-kaldı, 2020" }),
  ).toMatchObject({ status: null, shelves: ["yarım-kaldı", "2020"] });
});

it("leaves brackets without a number in the title", () => {
  expect(one({ Title: "Dune (Dune Chronicles, #1)" })).toMatchObject({
    title: "Dune",
    seriesTitle: "Dune Chronicles",
    seriesNumber: "1",
  });
  expect(one({ Title: "Şiirler (1950-1970)" })).toMatchObject({
    title: "Şiirler (1950-1970)",
    seriesTitle: null,
  });
});

it("names the people whose part the file does not tell", () => {
  expect(
    one({ Author: "Terry Pratchett", "Additional Authors": "Neil Gaiman, " }),
  ).toMatchObject({
    authors: ["Terry Pratchett"],
    otherContributors: ["Neil Gaiman"],
  });
});

it("splits a review that is longer than a note, without losing a word", () => {
  const review = Array.from(
    { length: 4_000 },
    (_, i) => `söz${String(i)}`,
  ).join(" ");
  const notes = one({ "My Review": review })?.notes ?? [];
  expect(notes.length).toBeGreaterThan(1);
  expect(notes.every((note) => Array.from(note).length <= 10_000)).toBe(true);
  expect(notes.join(" ")).toBe(review);
});

it("reports rows it cannot use and reads the others", () => {
  const good = { Author: "A", "Exclusive Shelf": "read" };
  const text = [
    header,
    row({ ...good, "Book Id": "1", Title: "Bir" }),
    row({ ...good, "Book Id": "2", Title: "" }),
    row({ ...good, "Book Id": "", Title: "Üç" }),
    row({ ...good, "Book Id": "1", Title: "Yine bir" }),
    '5,"Yarım kal',
  ].join("\r\n");
  const list = readGoodreads(text);
  expect(list?.books.map(({ title }) => title)).toEqual(["Bir"]);
  expect(list?.unreadable.map(({ line, reason }) => [line, reason])).toEqual([
    [3, "no-title"],
    [4, "no-id"],
    [5, "repeated"],
    [6, "cut-off"],
  ]);
});

it("reads a file that a Turkish spreadsheet has saved", () => {
  const text = [
    "Book Id;Title;Author;Exclusive Shelf;Date Read",
    "7;Aşk-ı Memnu;Halid Ziya Uşaklıgil;read;17.05.2024",
  ].join("\r\n");
  // "ş" and "ı" as Windows wrote them before UTF-8.
  const old = Uint8Array.from(text, (letter) =>
    letter === "ş" ? 0xfe : letter === "ı" ? 0xfd : letter.charCodeAt(0),
  );
  const list = readGoodreads(decodeText(old.buffer));
  expect(list?.books[0]).toMatchObject({
    title: "Aşk-ı Memnu",
    authors: ["Halid Ziya Uşaklıgil"],
    finishedOn: "2024-05-17",
  });
});

it("refuses another file", () => {
  expect(readGoodreads("")).toBeNull();
  expect(readGoodreads("Title,Author\nBir,İki")).toBeNull();
  expect(readGoodreads("<html></html>")).toBeNull();
});

it("reads thousands of books at once", () => {
  const list = read(
    ...Array.from({ length: 5_000 }, (_, index) => ({
      "Book Id": String(index),
      Title: `Kitap ${String(index)}`,
      Author: "Yazar",
      "Exclusive Shelf": "read",
      "My Review": "Uzun bir yorum. ".repeat(20),
    })),
  );
  expect(list?.books).toHaveLength(5_000);
});
