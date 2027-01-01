import type { ByteSource } from "./zip";

/**
 * One file the app works on in its own folder: a backup on its way to the
 * place the reader chooses, or one the reader picked.
 */
export interface BackupFile {
  /** Begins a new, empty file. */
  begin(): Promise<void>;
  append(bytes: Uint8Array<ArrayBuffer>): Promise<void>;
  /** What was written or picked. */
  open(): Promise<ByteSource>;
  /** `false` when the reader chose no place for it. */
  save(name: string): Promise<boolean>;
  /** `false` when the reader chose no file. */
  pick(): Promise<boolean>;
  discard(): Promise<void>;
}

/** For tests: `chosen` is what is picked, `saved` what was saved. */
export function createMemoryBackupFile(chosen?: Uint8Array<ArrayBuffer>) {
  let work = new Uint8Array(0);
  const saved = new Map<string, Uint8Array<ArrayBuffer>>();
  const file: BackupFile = {
    begin: () => {
      work = new Uint8Array(0);
      return Promise.resolve();
    },
    append: (bytes) => {
      const longer = new Uint8Array(work.length + bytes.length);
      longer.set(work);
      longer.set(bytes, work.length);
      work = longer;
      return Promise.resolve();
    },
    open: () => {
      const bytes = work;
      return Promise.resolve({
        size: bytes.length,
        read: (offset, length) =>
          Promise.resolve(bytes.slice(offset, offset + length)),
      });
    },
    save: (name) => {
      saved.set(name, work);
      return Promise.resolve(true);
    },
    pick: () => {
      if (chosen === undefined) return Promise.resolve(false);
      work = chosen;
      return Promise.resolve(true);
    },
    discard: () => {
      work = new Uint8Array(0);
      return Promise.resolve();
    },
  };
  return { file, saved };
}
