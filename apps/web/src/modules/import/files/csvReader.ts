export interface CsvRow {
  /** The line the row starts on; a quoted cell can hold line breaks. */
  readonly line: number;
  readonly cells: readonly string[];
}

export interface CsvTable {
  readonly rows: readonly CsvRow[];
  /** The last row opened a quote that the file never closes. */
  readonly isCutOff: boolean;
}

/** Reads comma, semicolon or tab separated text. Empty lines are left out. */
export function readCsv(text: string): CsvTable {
  const separator = separatorOf(text);
  const rows: CsvRow[] = [];
  let cells: string[] = [];
  let cell = "";
  let quoted = false;
  // A quote opens a quoted cell only as its first character: ="123" is text.
  let started = false;
  let line = 1;
  let rowLine = 1;

  const endCell = () => {
    cells.push(cell);
    cell = "";
    started = false;
  };
  const endRow = () => {
    endCell();
    if (cells.length > 1 || cells[0]?.trim() !== "")
      rows.push({ line: rowLine, cells });
    cells = [];
  };

  for (let index = text.startsWith("\uFEFF") ? 1 : 0; ; index++) {
    const character = text[index];
    if (character === undefined) break;
    if (character === "\n") line++;
    if (quoted) {
      if (character !== '"') cell += character;
      else if (text[index + 1] === '"') {
        cell += '"';
        index++;
      } else quoted = false;
    } else if (character === '"' && !started) {
      quoted = true;
      started = true;
    } else if (character === separator) endCell();
    else if (character === "\n") {
      endRow();
      rowLine = line;
    } else if (character !== "\r" || text[index + 1] !== "\n") {
      cell += character;
      started = true;
    }
  }
  if (cell !== "" || cells.length > 0 || quoted) endRow();
  return { rows, isCutOff: quoted };
}

// A Turkish spreadsheet saves the same table with semicolons.
function separatorOf(text: string): string {
  const header = text.slice(0, text.search(/[\r\n]|$/u));
  const count = (separator: string) => header.split(separator).length;
  return [",", ";", "\t"].reduce((best, separator) =>
    count(separator) > count(best) ? separator : best,
  );
}
