import { describe, expect, it } from "vitest";

import { groupAuthors } from "./authorGroups";

const once = (...names: string[]) =>
  names.map((name) => ({ name, bookCount: 1 }));

const grouped = (...names: string[]) => groupAuthors(once(...names));

describe("author name suggestions", () => {
  it.each([
    ["Friedrich Nietzsche", "Friedrich Wilhelm Nietzsche"],
    ["Balzac", "Honoré de Balzac"],
    ["Seneca", "Lucius Annaeus Seneca"],
    ["Asli Perker", "Aslı Perker"],
    ["Taner Sanlioglu", "Taner Şanlıoğlu"],
    ["Celal Şengör", "A. M. Celal Şengör"],
    ["Antoine De SaintExupery", "Antoine de Saint-Exupéry"],
    ["H. G. Wells", "Herbert George Wells"],
    ["J.R.R. Tolkien", "John Ronald Reuel Tolkien"],
    ["Nietzsche, Friedrich", "Friedrich Nietzsche"],
    ["Fyodor Dostoyevski", "Fyodor Dostoyevskiy"],
    ["Dr. Erdal Atabek", "Erdal Atabek"],
  ])("suggests that %s and %s are one", (left, right) => {
    expect(grouped(left, right)).toHaveLength(1);
  });

  it.each([
    ["Ali Kaya", "Ali Kara"],
    ["Hz. Ali", "Sabahattin Ali"],
    ["Orhan Veli", "Orhan Pamuk"],
    ["Ahmet Arslan", "Ahmet Akgündüz"],
    ["Ali Çimen", "Aslı Çimen"],
    ["George Orwell", "Orson Welles"],
    ["Thomas More", "Thomas Mann"],
    ["Nihat Behram", "Nesrin Kaya"],
  ])("keeps %s and %s apart", (left, right) => {
    expect(grouped(left, right)).toEqual([]);
  });

  it("offers the most used name", () => {
    expect(
      groupAuthors([
        { name: "Friedrich Wilhelm Nietzsche", bookCount: 3 },
        { name: "Friedrich Nietzsche", bookCount: 5 },
      ])[0]?.suggestion,
    ).toBe("Friedrich Nietzsche");
  });
});
