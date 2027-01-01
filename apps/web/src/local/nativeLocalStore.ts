import { registerPlugin } from "@capacitor/core";

import type { LocalCollection, LocalStore } from "./localStore";

interface LocalStoragePlugin {
  load(): Promise<{
    records: { collection: LocalCollection; id: string; body: string }[];
  }>;
  commit(options: {
    changes: readonly { collection: string; id: string; body: string | null }[];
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
  writePicture: async (name, picture) => {
    await LocalStorage.writePicture({ name, base64: await toBase64(picture) });
  },
  readPicture: async (name) => {
    const { base64 } = await LocalStorage.readPicture({ name });
    return base64 === undefined
      ? null
      : new Blob([Uint8Array.from(atob(base64), (c) => c.charCodeAt(0))], {
          type: "image/jpeg",
        });
  },
  deletePicture: (name) => LocalStorage.deletePicture({ name }),
};

async function toBase64(blob: Blob): Promise<string> {
  const bytes = new Uint8Array(await blob.arrayBuffer());
  let text = "";
  for (let at = 0; at < bytes.length; at += 0x8000)
    text += String.fromCharCode(...bytes.subarray(at, at + 0x8000));
  return btoa(text);
}
