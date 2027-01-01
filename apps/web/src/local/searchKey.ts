// The server's SearchKey: capital letters, accents and the Turkish i do not
// matter when books are searched or sorted.
const FROM = "İIıÇçĞğÖöŞşÜüÂâÎîÛû" + "ÁáÀàÄäÃãÅåÉéÈèÊêËëÍíÌìÏïÓóÒòÔôÕõÚúÙùÑñ";
const TO = "iiiccggoossuuaaiiuu" + "aaaaaaaaaaeeeeeeeeiiiiiioooooooouuuunn";

const letters = new Map(
  Array.from(FROM, (letter, index) => [letter, TO.charAt(index)]),
);

export const foldText = (text: string) =>
  Array.from(text, (letter) => letters.get(letter) ?? letter)
    .join("")
    .toLowerCase();

/** For what somebody typed: an accent may come as a letter of its own. */
export const foldQuery = (text: string) => foldText(text.normalize("NFC"));
