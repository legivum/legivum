import { registerPlugin } from "@capacitor/core";

type NamedFile = Readonly<{ name: string; mimeType: string }>;

interface FileSavePlugin {
  save(
    options: NamedFile &
      (
        | Readonly<{ text: string }>
        | Readonly<{ base64: string }>
        // The file that the BackupFile plugin has just finished.
        | Readonly<{ backup: true }>
      ),
  ): Promise<{ saved: boolean }>;
  share(options: NamedFile & Readonly<{ base64: string }>): Promise<void>;
}

export const FileSave = registerPlugin<FileSavePlugin>("FileSave");
