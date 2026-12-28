type WantedBook = Readonly<{ title: string; author: string | null }>;

// Lost accents, capitals and punctuation do not make another book.
function key(text: string | null): string {
  return (text ?? "")
    .replaceAll("ı", "i")
    .normalize("NFD")
    .replace(/\p{M}/gu, "")
    .toLowerCase()
    .split(/[^\p{L}\p{N}]+/u)
    .filter((word) => word !== "")
    .join(" ");
}

/** The same title, unless two named authors differ; see WantedBookKey.cs. */
export function findSameBook<Listed extends WantedBook>(
  listed: readonly Listed[],
  wanted: WantedBook,
): Listed | null {
  const title = key(wanted.title);
  const author = key(wanted.author);
  return (
    listed.find((entry) => {
      const other = key(entry.author);
      return (
        key(entry.title) === title &&
        (author === "" ||
          other === "" ||
          author.includes(other) ||
          other.includes(author))
      );
    }) ?? null
  );
}
