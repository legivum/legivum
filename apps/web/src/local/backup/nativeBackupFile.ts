import { registerPlugin } from "@capacitor/core";

import { FileSave } from "../../shared/platform/nativeFileSave";
import { base64ToBytes, bytesToBase64 } from "../nativeLocalStore";
import type { BackupFile } from "./backupFile";

interface BackupFilePlugin {
  begin(): Promise<void>;
  append(options: { base64: string }): Promise<void>;
  size(): Promise<{ size: number }>;
  read(options: { offset: number; length: number }): Promise<{
    base64: string;
  }>;
  pick(): Promise<{ picked: boolean }>;
  discard(): Promise<void>;
}

const Native = registerPlugin<BackupFilePlugin>("BackupFile");

export const nativeBackupFile: BackupFile = {
  begin: () => Native.begin(),
  append: (bytes) => Native.append({ base64: bytesToBase64(bytes) }),
  open: async () => ({
    size: (await Native.size()).size,
    read: async (offset, length) =>
      base64ToBytes((await Native.read({ offset, length })).base64),
  }),
  save: async (name) =>
    (
      await FileSave.save({
        name,
        mimeType: "application/zip",
        backup: true,
      })
    ).saved,
  pick: async () => (await Native.pick()).picked,
  discard: () => Native.discard(),
};
