import { registerPlugin } from "@capacitor/core";

import type { LocalCollection, LocalStore, RecordStore } from "./localStore";

interface LocalStoragePlugin {
  /** With an account, the records of that account on its server. */
  load(options?: { account: string }): Promise<{
    records: { collection: LocalCollection; id: string; body: string }[];
  }>;
  commit(options: {
    changes: readonly { collection: string; id: string; body: string | null }[];
    /** Takes every earlier record away in the same step. */
    clear?: boolean;
    account?: string;
  }): Promise<void>;
  writePicture(options: { name: string; base64: string }): Promise<void>;
  readPicture(options: { name: string }): Promise<{ base64?: string }>;
  deletePicture(options: { name: string }): Promise<void>;
}

const LocalStorage = registerPlugin<LocalStoragePlugin>("LocalStorage");

/** The app's own folder on the phone: a database, and a file per picture. */
export const nativeLocalStore: LocalStore = {
  load: async () => (await LocalStorage.load()).records,
  commit: (changes) => LocalStorage.commit({ changes }),
  replaceAll: (records) =>
    LocalStorage.commit({ changes: records, clear: true }),
  writePicture: async (name, picture) => {
    await LocalStorage.writePicture({ name, base64: await toBase64(picture) });
  },
  readPicture: async (name) => {
    const { base64 } = await LocalStorage.readPicture({ name });
    return base64 === undefined
      ? null
      : new Blob([base64ToBytes(base64)], {
          type: "image/jpeg",
        });
  },
  deletePicture: (name) => LocalStorage.deletePicture({ name }),
};

/** What the layer keeps for one account on one server. */
export const nativeAccountStore = (account: string): RecordStore => ({
  load: async () => (await LocalStorage.load({ account })).records,
  commit: (changes) => LocalStorage.commit({ changes, account }),
});

const toBase64 = async (blob: Blob) =>
  bytesToBase64(new Uint8Array(await blob.arrayBuffer()));

export const base64ToBytes = (base64: string): Uint8Array<ArrayBuffer> =>
  Uint8Array.from(atob(base64), (c) => c.charCodeAt(0));

export function bytesToBase64(bytes: Uint8Array): string {
  let text = "";
  for (let at = 0; at < bytes.length; at += 0x8000)
    text += String.fromCharCode(...bytes.subarray(at, at + 0x8000));
  return btoa(text);
}
