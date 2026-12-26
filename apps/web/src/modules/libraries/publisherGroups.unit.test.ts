import { describe, expect, it } from "vitest";

import { groupPublishers } from "./publisherGroups";

const once = (...names: string[]) =>
  names.map((name) => ({ name, bookCount: 1 }));

const grouped = (...names: string[]) =>
  groupPublishers(once(...names)).map((group) =>
    group.names.map((item) => item.name).sort(),
  );

describe("publisher name suggestions", () => {
  it("brings the spellings of one publisher together", () => {
    expect(
      grouped(
        "Türkiye İş Bankası",
        "İş Bankası Kültür Yayınları",
        "Is Bankasi Kültür Yayinlari",
        "TÜRKİYE İŞ BANKASI KÜLTÜR YAYINLARI",
        "Metis",
      ),
    ).toEqual([
      [
        "Is Bankasi Kültür Yayinlari",
        "TÜRKİYE İŞ BANKASI KÜLTÜR YAYINLARI",
        "Türkiye İş Bankası",
        "İş Bankası Kültür Yayınları",
      ],
    ]);
  });

  it.each([
    ["Metis", "Metis Yayınları"],
    ["Yapı Kredi Yayınları", "YKY"],
    ["Yapı Kredi", "YapıKredi Yayınları"],
    ["Yapı Kredi Yayınları", "Yapı Kredi Kültür Sanat Yayıncılık A.Ş."],
    ["İletişim", "İletisim Yay."],
    ["Ayrıntı Yayınları", "Ayrinti"],
    ["Everest Yayınları", "Evereest"],
  ])("suggests that %s and %s are one", (left, right) => {
    expect(grouped(left, right)).toHaveLength(1);
  });

  it.each([
    ["Can Yayınları", "Can Çocuk Yayınları"],
    ["Say Yayınları", "Sel Yayıncılık"],
    ["Kültür Yayınları", "Sanat Yayınları"],
    ["Alfa", "Alfa Bilim"],
    ["Penguin Books", "Oxford University Press"],
    ["Doğu Kitabevi", "Doğu Batı Yayınları"],
  ])("keeps %s and %s apart", (left, right) => {
    expect(grouped(left, right)).toEqual([]);
  });

  it("offers the most used wording with its Turkish letters", () => {
    expect(
      groupPublishers([
        { name: "Is Bankasi Kültür Yayinlari", bookCount: 9 },
        { name: "İş Bankası Kültür Yayınları", bookCount: 2 },
        { name: "Türkiye İş Bankası", bookCount: 10 },
      ])[0]?.suggestion,
    ).toBe("İş Bankası Kültür Yayınları");
  });
});
