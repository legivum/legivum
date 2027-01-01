import { useState } from "react";
import { useTranslation } from "react-i18next";

import { nativeBackupFile } from "../../../local/backup/nativeBackupFile";
import type { LocalBackend } from "../../../local/localBackend";
import { useToast } from "../../../shared/ui/toastContext";

const fileName = (savedAt: Date) => {
  const two = (number: number) => number.toString().padStart(2, "0");
  return `legivum-backup-${savedAt.getFullYear().toString()}-${two(savedAt.getMonth() + 1)}-${two(savedAt.getDate())}.zip`;
};

/** Saves everything into one file and says how it went. */
export function useSaveBackup(backend: LocalBackend): {
  readonly save: () => Promise<void>;
  readonly progress: { readonly done: number; readonly all: number } | null;
} {
  const { t } = useTranslation();
  const notify = useToast();
  const [progress, setProgress] = useState<{
    readonly done: number;
    readonly all: number;
  } | null>(null);

  const save = async () => {
    setProgress({ done: 0, all: 1 });
    try {
      const saved = await backend.backUp(
        nativeBackupFile,
        fileName,
        (done, all) => {
          setProgress({ done, all });
        },
      );
      if (saved !== null)
        notify(
          saved.lostPictures === 0
            ? t("phone.backup.saved", {
                books: t("phone.books", { count: saved.books }),
              })
            : t("phone.backup.savedWithout", { count: saved.lostPictures }),
          undefined,
          saved.lostPictures > 0,
        );
    } catch {
      notify(t("phone.backup.failed"), undefined, true);
    } finally {
      setProgress(null);
    }
  };
  return { save, progress };
}
