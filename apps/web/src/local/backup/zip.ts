// A plain ZIP file without compression: pictures do not get smaller, and any
// computer can open it. Written and read in pieces, because it can be larger
// than what fits in the memory of a phone.

export interface ByteSource {
  readonly size: number;
  read(offset: number, length: number): Promise<Uint8Array<ArrayBuffer>>;
}

/** The file is not what it should be, for example cut off or changed. */
export class DamagedFile extends Error {}

const LOCAL = 0x04034b50;
const CENTRAL = 0x02014b50;
const END = 0x06054b50;
const LOCAL_SIZE = 30;
const CENTRAL_SIZE = 46;
const END_SIZE = 22;
/** The names are UTF-8. */
const FLAGS = 0x0800;
const MAXIMUM_ENTRIES = 0xfffe;
const MAXIMUM_SIZE = 0xffff_fffe;

const table = Uint32Array.from({ length: 256 }, (_, index) => {
  let value = index;
  for (let bit = 0; bit < 8; bit += 1)
    value = value & 1 ? (value >>> 1) ^ 0xedb88320 : value >>> 1;
  return value;
});

export function crc32(bytes: Uint8Array): number {
  let value = 0xffff_ffff;
  for (const byte of bytes)
    value = (table[(value ^ byte) & 0xff] ?? 0) ^ (value >>> 8);
  return (value ^ 0xffff_ffff) >>> 0;
}

interface Entry {
  readonly name: Uint8Array<ArrayBuffer>;
  readonly crc: number;
  readonly size: number;
  readonly offset: number;
}

/** The fields a file's two headers share. */
function describe(view: DataView, at: number, { crc, size, name }: Entry) {
  view.setUint16(at, 20, true);
  view.setUint16(at + 2, FLAGS, true);
  // Stored as it is, with the first day a ZIP file knows as its date.
  view.setUint32(at + 4, 0, true);
  view.setUint16(at + 8, 0x21, true);
  view.setUint32(at + 10, crc, true);
  view.setUint32(at + 14, size, true);
  view.setUint32(at + 18, size, true);
  view.setUint16(at + 22, name.length, true);
}

export class ZipWriter {
  readonly #append: (bytes: Uint8Array<ArrayBuffer>) => Promise<void>;
  readonly #entries: Entry[] = [];
  #offset = 0;

  constructor(append: (bytes: Uint8Array<ArrayBuffer>) => Promise<void>) {
    this.#append = append;
  }

  async add(name: string, bytes: Uint8Array<ArrayBuffer>): Promise<void> {
    const entry = {
      name: new TextEncoder().encode(name),
      crc: crc32(bytes),
      size: bytes.length,
      offset: this.#offset,
    };
    const header = new DataView(new ArrayBuffer(LOCAL_SIZE));
    header.setUint32(0, LOCAL, true);
    describe(header, 4, entry);
    await this.#write(new Uint8Array(header.buffer), entry.name, bytes);
    this.#entries.push(entry);
  }

  async finish(): Promise<void> {
    const start = this.#offset;
    for (const entry of this.#entries) {
      const header = new DataView(new ArrayBuffer(CENTRAL_SIZE));
      header.setUint32(0, CENTRAL, true);
      header.setUint16(4, 20, true);
      describe(header, 6, entry);
      header.setUint32(42, entry.offset, true);
      await this.#write(new Uint8Array(header.buffer), entry.name);
    }
    const end = new DataView(new ArrayBuffer(END_SIZE));
    end.setUint32(0, END, true);
    end.setUint16(8, this.#entries.length, true);
    end.setUint16(10, this.#entries.length, true);
    end.setUint32(12, this.#offset - start, true);
    end.setUint32(16, start, true);
    await this.#write(new Uint8Array(end.buffer));
  }

  async #write(...parts: readonly Uint8Array<ArrayBuffer>[]): Promise<void> {
    const size = parts.reduce((total, part) => total + part.length, 0);
    if (
      this.#offset + size > MAXIMUM_SIZE ||
      this.#entries.length > MAXIMUM_ENTRIES
    )
      throw new RangeError("The backup is too large for one file.");
    const joined = new Uint8Array(size);
    let at = 0;
    for (const part of parts) {
      joined.set(part, at);
      at += part.length;
    }
    await this.#append(joined);
    this.#offset += size;
  }
}

/** Opens what `ZipWriter` wrote, and refuses everything else. */
export class ZipReader {
  readonly #source: ByteSource;
  readonly #entries: ReadonlyMap<string, Entry>;

  private constructor(source: ByteSource, entries: ReadonlyMap<string, Entry>) {
    this.#source = source;
    this.#entries = entries;
  }

  static async open(source: ByteSource): Promise<ZipReader> {
    const end = await viewOf(source, source.size - END_SIZE, END_SIZE);
    const count = end.getUint16(10, true);
    const size = end.getUint32(12, true);
    const start = end.getUint32(16, true);
    if (
      end.getUint32(0, true) !== END ||
      start + size + END_SIZE !== source.size
    )
      throw new DamagedFile("The end of the file is missing.");
    const list = await viewOf(source, start, size);
    const entries = new Map<string, Entry>();
    let at = 0;
    for (let index = 0; index < count; index += 1) {
      if (at + CENTRAL_SIZE > size || list.getUint32(at, true) !== CENTRAL)
        throw new DamagedFile("The list of files is damaged.");
      const length = list.getUint16(at + 28, true);
      const next =
        at +
        CENTRAL_SIZE +
        length +
        list.getUint16(at + 30, true) +
        list.getUint16(at + 32, true);
      if (next > size || list.getUint16(at + 10, true) !== 0)
        throw new DamagedFile("The list of files is damaged.");
      const name = new Uint8Array(
        list.buffer,
        list.byteOffset + at + CENTRAL_SIZE,
        length,
      );
      entries.set(new TextDecoder().decode(name), {
        name,
        crc: list.getUint32(at + 16, true),
        size: list.getUint32(at + 24, true),
        offset: list.getUint32(at + 42, true),
      });
      at = next;
    }
    return new ZipReader(source, entries);
  }

  get names(): readonly string[] {
    return [...this.#entries.keys()];
  }

  /** The whole file, checked against what was written down about it. */
  async read(name: string): Promise<Uint8Array<ArrayBuffer>> {
    const entry = this.#entries.get(name);
    if (entry === undefined) throw new DamagedFile(`${name} is missing.`);
    const header = await viewOf(this.#source, entry.offset, LOCAL_SIZE);
    if (header.getUint32(0, true) !== LOCAL)
      throw new DamagedFile(`${name} is not where it should be.`);
    const start =
      entry.offset +
      LOCAL_SIZE +
      header.getUint16(26, true) +
      header.getUint16(28, true);
    const bytes = await bytesOf(this.#source, start, entry.size);
    if (crc32(bytes) !== entry.crc)
      throw new DamagedFile(`${name} was changed.`);
    return bytes;
  }
}

async function bytesOf(
  source: ByteSource,
  offset: number,
  length: number,
): Promise<Uint8Array<ArrayBuffer>> {
  if (offset < 0 || offset + length > source.size)
    throw new DamagedFile("The file is too short.");
  const bytes =
    length === 0 ? new Uint8Array(0) : await source.read(offset, length);
  if (bytes.length !== length) throw new DamagedFile("The file is too short.");
  return bytes;
}

async function viewOf(source: ByteSource, offset: number, length: number) {
  const bytes = await bytesOf(source, offset, length);
  return new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
}
