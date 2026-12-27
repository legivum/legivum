import { registerPlugin } from "@capacitor/core";

interface FileSavePlugin {
  save(options: {
    name: string;
    mimeType: string;
    text: string;
  }): Promise<{ saved: boolean }>;
}

export const FileSave = registerPlugin<FileSavePlugin>("FileSave");
