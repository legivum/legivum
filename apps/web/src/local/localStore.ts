/** What the phone keeps when there is no server: small records and pictures. */
export type LocalCollection =
  | "profile"
  | "library"
  | "book"
  | "location"
  | "cover"
  | "request"
  | "reading"
  | "rating"
  | "list"
  | "wanted"
  | "session"
  | "note"
  | "goal"
  // Only while the books are copied to a server; never in a backup.
  | "move"
  | "sent"
  // Only on a phone or in a browser that has a server.
  | "work"
  | "row"
  | "sync"
  | "change";

export interface LocalRecord {
  readonly collection: LocalCollection;
  readonly id: string;
  /** JSON text; `null` in a change takes the record away. */
  readonly body: string;
}

export type LocalChange = Omit<LocalRecord, "body"> & {
  readonly body: string | null;
};

export interface RecordStore {
  /** Everything but the pictures. */
  load(): Promise<readonly LocalRecord[]>;
  /** All of the changes or none; they are on the disk when this resolves. */
  commit(changes: readonly LocalChange[]): Promise<void>;
}

export interface LocalStore extends RecordStore {
  /** These records in the place of all there were; again all or none. */
  replaceAll(records: readonly LocalRecord[]): Promise<void>;
  /** Pictures never change: another picture has another name. */
  writePicture(name: string, picture: Blob): Promise<void>;
  readPicture(name: string): Promise<Blob | null>;
  deletePicture(name: string): Promise<void>;
}

/** For tests; `disk` outlives the store as a phone's disk outlives the app. */
export interface MemoryDisk {
  readonly records: Map<string, LocalRecord>;
  readonly pictures: Map<string, Blob>;
}

export const createMemoryDisk = (): MemoryDisk => ({
  records: new Map(),
  pictures: new Map(),
});

export function createMemoryStore(disk: MemoryDisk): LocalStore {
  const key = (change: LocalChange) => `${change.collection}/${change.id}`;
  return {
    load: () => Promise.resolve([...disk.records.values()]),
    commit: (changes) => {
      for (const change of changes)
        if (change.body === null) disk.records.delete(key(change));
        else disk.records.set(key(change), { ...change, body: change.body });
      return Promise.resolve();
    },
    replaceAll: (records) => {
      disk.records.clear();
      for (const record of records) disk.records.set(key(record), record);
      return Promise.resolve();
    },
    writePicture: (name, picture) => {
      disk.pictures.set(name, picture);
      return Promise.resolve();
    },
    readPicture: (name) => Promise.resolve(disk.pictures.get(name) ?? null),
    deletePicture: (name) => {
      disk.pictures.delete(name);
      return Promise.resolve();
    },
  };
}
