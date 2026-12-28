// FIPS 180-4. The constants are the first 32 bits of the fractional parts of
// the square and cube roots of the first primes.
const primes = Array.from({ length: 312 }, (_, index) => index).filter(
  (candidate) =>
    candidate > 1 &&
    !Array.from({ length: candidate }, (_, index) => index).some(
      (divisor) => divisor > 1 && candidate % divisor === 0,
    ),
);
const fraction = (root: number) => ((root % 1) * 0x1_0000_0000) | 0;
const initial = primes.slice(0, 8).map((prime) => fraction(Math.sqrt(prime)));
const rounds = primes.map((prime) => fraction(Math.cbrt(prime)));

const turn = (value: number, by: number) =>
  (value >>> by) | (value << (32 - by));

/** The SHA-256 digest as text, on encrypted and plain addresses alike. */
export function sha256Hex(text: string): string {
  const bytes = new TextEncoder().encode(text);
  const blocks = Math.ceil((bytes.length + 9) / 64);
  const padded = new Uint8Array(blocks * 64);
  padded.set(bytes);
  padded[bytes.length] = 0x80;
  const view = new DataView(padded.buffer);
  view.setUint32(padded.length - 4, bytes.length * 8);

  const state = Int32Array.from(initial);
  const words = new Int32Array(64);
  const word = (index: number) => words[index] ?? 0;
  for (let block = 0; block < blocks; block += 1) {
    for (let index = 0; index < 16; index += 1)
      words[index] = view.getInt32(block * 64 + index * 4);
    for (let index = 16; index < 64; index += 1) {
      const early = word(index - 15);
      const late = word(index - 2);
      words[index] =
        word(index - 16) +
        (turn(early, 7) ^ turn(early, 18) ^ (early >>> 3)) +
        word(index - 7) +
        (turn(late, 17) ^ turn(late, 19) ^ (late >>> 10));
    }
    let [a = 0, b = 0, c = 0, d = 0, e = 0, f = 0, g = 0, h = 0] = state;
    for (let index = 0; index < 64; index += 1) {
      const first =
        (h +
          (turn(e, 6) ^ turn(e, 11) ^ turn(e, 25)) +
          ((e & f) ^ (~e & g)) +
          (rounds[index] ?? 0) +
          word(index)) |
        0;
      const second =
        ((turn(a, 2) ^ turn(a, 13) ^ turn(a, 22)) +
          ((a & b) ^ (a & c) ^ (b & c))) |
        0;
      [h, g, f, e, d, c, b, a] = [
        g,
        f,
        e,
        (d + first) | 0,
        c,
        b,
        a,
        (first + second) | 0,
      ];
    }
    [a, b, c, d, e, f, g, h].forEach((value, index) => {
      state[index] = (state[index] ?? 0) + value;
    });
  }
  return [...state]
    .map((value) => (value >>> 0).toString(16).padStart(8, "0"))
    .join("");
}
