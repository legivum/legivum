// A home server without a terminal writes a setup code into its data folder.
// People type it from another screen, so spaces, dashes and small letters are
// all fine. The server decides whether the code is the right one.

const wellFormedCode = /^[2-9A-HJKMNP-Z]{20}$/;

export function setupCodeCredential(typed: string): string | null {
  const characters = typed.replace(/[\s\-–—]/gu, "").toUpperCase();
  return wellFormedCode.test(characters) ? `v2.${characters}` : null;
}
