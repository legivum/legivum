export type CsvValue = string | number | null | undefined;

/** Turkish spreadsheets split cells at semicolons and write 4,5. */
export interface CsvStyle {
  readonly separator: ";" | ",";
  readonly decimal: "," | ".";
}

export function csvStyle(language: string): CsvStyle {
  return language.startsWith("tr")
    ? { separator: ";", decimal: "," }
    : { separator: ",", decimal: "." };
}

const BYTE_ORDER_MARK = "\uFEFF";

/** A file that Excel, LibreOffice and Google Sheets open as it is. */
export function toCsv(
  header: readonly string[],
  rows: readonly (readonly CsvValue[])[],
  style: CsvStyle,
): string {
  const lines = [header, ...rows].map((row) =>
    row.map((value) => cell(value, style)).join(style.separator),
  );
  // Without the mark, Excel reads Turkish letters wrongly.
  return `${BYTE_ORDER_MARK}${lines.join("\r\n")}\r\n`;
}

function cell(value: CsvValue, { separator, decimal }: CsvStyle): string {
  if (value === null || value === undefined) return "";
  if (typeof value === "number") return String(value).replace(".", decimal);
  // Spreadsheets run a text that starts like a formula. Other members of a
  // library can write such a title.
  const text = /^[=+\-@\t\r]/u.test(value) ? `'${value}` : value;
  return text.includes(separator) || /["\r\n]/u.test(text)
    ? `"${text.replaceAll('"', '""')}"`
    : text;
}
