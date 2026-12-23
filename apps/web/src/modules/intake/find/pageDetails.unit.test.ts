import { describe, expect, it } from "vitest";

import type { BookCandidate } from "./bookSearchApi";
import {
  bookFromPage,
  combinePageDetails,
  isEmpty,
  readPageDetails,
  withPageDetails,
} from "./pageDetails";

const read = (text: string) => readPageDetails({ text });

const candidate: BookCandidate = {
  isbn: "9789755106823",
  title: "Simyacı",
  subtitle: null,
  editionLanguage: "tur",
  publisher: "Can Yayınları",
  publicationPlace: null,
  publicationYear: 1996,
  pageCount: 184,
  editionNumber: null,
  editionStatement: null,
  authors: ["Paulo Coelho"],
  translators: [],
  format: "Print",
  sharedEditionId: null,
  provider: "OpenLibrary",
  sourceUrl: null,
};

// The layouts of common Turkish publishers, as the reader returns them.
const can = `Simyacı, Paulo Coelho
Portekizce aslından çeviren: Özdemir İnce
© 1988, Paulo Coelho
© 1996, Can Sanat Yayınları A.Ş.
1. basım: Mayıs 1996
155. basım: Ocak 2021, İstanbul
Bu kitabın 155. baskısı 10 000 adet yapılmıştır.
Kapak baskı: Azra Matbaası
ISBN 978-975-07-2643-9`;
const yky = `Yapı Kredi Yayınları - 1138
Kürk Mantolu Madonna / Sabahattin Ali
Baskı: Promat Basım Yayım San. ve Tic. A.Ş.
1. baskı: Remzi Kitabevi, 1943
YKY'de 1. baskı: İstanbul, Mart 1998
84. baskı: İstanbul, Haziran 2017
ISBN 978-975-363-802-9
160 sayfa`;
const isBankasi = `TÜRKİYE İŞ BANKASI KÜLTÜR YAYINLARI
YUNANCA ASLINDAN CEVIREN: Y. EMRE CEREN
GENEL YAYIN YÖNETMENİ: ALİ BERKTAY
I. BASIM OCAK 2018, İSTANBUL
XIX. BASIM NİSAN 2022, İSTANBUL
ISBN 978-605-295-402-7 (KARTON KAPAKLI)`;

describe("the page with the printing details", () => {
  it.each([
    [
      "Can",
      can,
      {
        isbn: "9789750726439",
        translators: ["Özdemir İnce"],
        publisher: "Can Sanat Yayınları",
        publicationPlace: "İstanbul",
        publicationYear: 2021,
        editionNumber: 155,
        editionStatement: "155. baskı",
        pageCount: null,
      },
    ],
    [
      "Yapı Kredi",
      yky,
      {
        isbn: "9789753638029",
        translators: [],
        publisher: "Yapı Kredi Yayınları",
        publicationPlace: "İstanbul",
        publicationYear: 2017,
        editionNumber: 84,
        editionStatement: "84. baskı",
        pageCount: 160,
      },
    ],
    [
      "İş Bankası",
      isBankasi,
      {
        isbn: "9786052954027",
        translators: ["Y. EMRE CEREN"],
        publisher: "TÜRKİYE İŞ BANKASI KÜLTÜR YAYINLARI",
        publicationPlace: "İstanbul",
        publicationYear: 2022,
        editionNumber: 19,
        editionStatement: "19. baskı",
        pageCount: null,
      },
    ],
  ])("is read the way %s prints it", (_, text, expected) => {
    expect(read(text)).toEqual(expected);
  });

  it.each([
    ["Basım yeri: Ankara", "Ankara"],
    ["İstanbul, Ocak 2021", "İstanbul"],
    ["3. baskı: Kasım 2020, New York", "New York"],
    ["Printed in Great Britain", null],
    ["LONDON, 2015\nPrinted in China", "London"],
    ["ISTANBUL, 2021", "İstanbul"],
    ["12. Basım: Metis, 2015", null],
    ["2. Baskı: Ekim 2010 Sena Ofset", null],
    ["2. Baskı: Mayıs 2019", null],
    ["2. baskı: 2019, Can Yayınları", null],
    ["5. baskı: Eylül 2020 (3000 adet)", null],
    ["O yıl, 1984, soğuktu.", null],
    ["© Orhan Pamuk, 1996\n1. baskı: Ocak 2021", null],
    [
      "12. Baskı 2004, İstanbul\n© Orhan Pamuk 1994\nİletişim Yayınları",
      "İstanbul",
    ],
    ["Orhan Pamuk, 1996", null],
    ["© Suhrkamp Verlag 1951\n3. baskı 2010", null],
    ["Copyright © 1999 Paul Auster\nBirinci Basım: Eylül 2001", null],
    ["First published in English", null],
  ])("finds the place in %s", (text, place) => {
    expect(read(text).publicationPlace).toBe(place);
  });

  it("is read in English too", () => {
    expect(
      read("Copyright © 2003 by Someone\n2nd edition, 2009\n416 pages"),
    ).toMatchObject({
      editionNumber: 2,
      publicationYear: 2009,
      pageCount: 416,
    });
    expect(read("© 1998 Someone\n© 2004 Someone Else").publicationYear).toBe(
      2004,
    );
  });

  it("says when nothing on it is usable", () => {
    expect(isEmpty(read("Birinci bölüm\nO sabah erken uyandı."))).toBe(true);
    expect(isEmpty(read(can))).toBe(false);
  });

  it("decides the printing and fills in what the catalogue lacks", () => {
    expect(withPageDetails(candidate, read(can))).toMatchObject({
      isbn: "9789755106823",
      publisher: "Can Yayınları",
      pageCount: 184,
      publicationPlace: "İstanbul",
      publicationYear: 2021,
      editionNumber: 155,
      editionStatement: "155. baskı",
      translators: ["Özdemir İnce"],
    });
  });

  it("leaves a shared edition as it is", () => {
    const shared = { ...candidate, sharedEditionId: "shared" };
    expect(withPageDetails(shared, read(can))).toBe(shared);
  });

  it("adds a second page to the first", () => {
    const both = combinePageDetails(read(can), read("160 sayfa"));
    expect(both).toMatchObject({ editionNumber: 155, pageCount: 160 });
  });

  it("describes a book no catalogue knows", () => {
    expect(bookFromPage("Bilinmeyen Kitap", read(yky))).toMatchObject({
      title: "Bilinmeyen Kitap",
      isbn: "9789753638029",
      publisher: "Yapı Kredi Yayınları",
      pageCount: 160,
    });
  });
});
