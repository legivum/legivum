import { describe, expect, it } from "vitest";

import { csvStyle, toCsv } from "./csv";

const turkish = csvStyle("tr");
const english = csvStyle("en-GB");
const body = (text: string) => text.slice(1).split("\r\n").slice(1, -1);

describe("a file for spreadsheets", () => {
  it("starts with the mark Excel needs and ends every line", () => {
    expect(toCsv(["Başlık", "Puan"], [["Çalıkuşu", 4.5]], turkish)).toBe(
      "\uFEFFBaşlık;Puan\r\nÇalıkuşu;4,5\r\n",
    );
    expect(toCsv(["Title"], [], english)).toBe("\uFEFFTitle\r\n");
  });

  it("quotes only what would break a cell", () => {
    expect(
      body(
        toCsv(
          ["a", "b", "c", "d"],
          [["x;y", "x,y", 'He said "no"', null]],
          turkish,
        ),
      ),
    ).toEqual(['"x;y";x,y;"He said ""no""";']);
    expect(body(toCsv(["a", "b"], [["x;y", "x,y"]], english))).toEqual([
      'x;y,"x,y"',
    ]);
    expect(toCsv(["a"], [["one\ntwo"]], english)).toContain('"one\ntwo"');
  });

  it("lets no title run as a formula", () => {
    expect(
      body(toCsv(["a", "b", "c", "d"], [["=1+1", "@home", "-5", -5]], english)),
    ).toEqual(["'=1+1,'@home,'-5,-5"]);
  });
});
