// node scripts/local/tryMove.ts <address> <session file> [books]
// Walks the move from a phone to a fresh, throwaway server; see
// src/local/test/moveWalk.ts. Never use a server somebody keeps books on.
// `askServer.ts` signs in and writes the session file.
import { Buffer } from "node:buffer";
import { readFileSync } from "node:fs";
import { deflateSync, crc32 } from "node:zlib";
import { createServer } from "vite";

const [base = "", sessionFile = "", count = "300"] = process.argv.slice(2);
const session = JSON.parse(readFileSync(sessionFile, "utf8")) as {
  readonly cookie: string;
  readonly csrf: string;
};

/** A plain picture with its own size and colour. */
function png(width: number, height: number, colour: number): Blob {
  const chunk = (type: string, data: Buffer) => {
    const body = Buffer.concat([Buffer.from(type), data]);
    const out = Buffer.alloc(8 + body.length);
    out.writeUInt32BE(data.length);
    body.copy(out, 4);
    out.writeUInt32BE(crc32(body), 4 + body.length);
    return out;
  };
  const head = Buffer.alloc(13);
  head.writeUInt32BE(width);
  head.writeUInt32BE(height, 4);
  head.set([8, 2, 0, 0, 0], 8);
  const line = Buffer.alloc(1 + width * 3);
  for (let at = 1; at < line.length; at += 1)
    line[at] = (colour + at * 7) % 256;
  const rows = Buffer.concat(Array.from({ length: height }, () => line));
  return new Blob(
    [
      Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]),
      chunk("IHDR", head),
      chunk("IDAT", deflateSync(rows)),
      chunk("IEND", Buffer.alloc(0)),
    ],
    { type: "image/png" },
  );
}

// The app's own files, as the app is built from them.
const vite = await createServer({
  server: { middlewareMode: true },
  appType: "custom",
  logLevel: "error",
});
const { walkMove } = (await vite.ssrLoadModule(
  "/src/local/test/moveWalk.ts",
)) as {
  readonly walkMove: (options: {
    readonly base: string;
    readonly books: number;
    readonly send: typeof globalThis.fetch;
    readonly picture: (index: number, side: "front" | "spine") => unknown;
    readonly say: (line: string) => void;
  }) => Promise<boolean>;
};
const isGood = await walkMove({
  base,
  books: Number(count),
  send: (input, init) =>
    fetch(input, {
      ...init,
      headers: {
        ...(init?.headers as Record<string, string> | undefined),
        Cookie: session.cookie,
        Origin: base,
        "X-CSRF-Token": session.csrf,
      },
    }),
  picture: (index, side) => {
    const width = side === "front" ? 400 + (index % 200) : 60 + (index % 30);
    const height = 620 + (index % 90);
    return { blob: png(width, height, index), width, height };
  },
  say: (line) => {
    console.log(line);
  },
});
await vite.close();
process.exitCode = isGood ? 0 : 1;
