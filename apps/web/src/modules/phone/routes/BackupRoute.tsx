import { useState } from "react";
import { useTranslation } from "react-i18next";
import { Navigate } from "react-router";

import { nativeBackupFile } from "../../../local/backup/nativeBackupFile";
import type { LocalBackend } from "../../../local/localBackend";
import { useLocalBackend } from "../../../local/localBackendContext";
import { PageHeader } from "../../../shared/ui/PageHeader";
import { useToast } from "../../../shared/ui/toastContext";
import { RestoreBackup } from "../components/RestoreBackup";
import { WorkProgress } from "../components/WorkProgress";

export function BackupRoute() {
  const backend = useLocalBackend();
  return backend === null ? (
    <Navigate to="/" replace />
  ) : (
    <BackupPage backend={backend} />
  );
}

const fileName = (savedAt: Date) => {
  const two = (number: number) => number.toString().padStart(2, "0");
  return `legivum-backup-${savedAt.getFullYear().toString()}-${two(savedAt.getMonth() + 1)}-${two(savedAt.getDate())}.zip`;
};

function BackupPage({ backend }: Readonly<{ backend: LocalBackend }>) {
  const { t, i18n } = useTranslation();
  const notify = useToast();
  const [progress, setProgress] = useState<{
    readonly done: number;
    readonly all: number;
  } | null>(null);
  const last = backend.profile?.backup;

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

  return (
    <section className="page page--narrow">
      <PageHeader
        title={t("phone.backup.title")}
        meta={t("phone.backup.subtitle")}
      />
      <section className="panel" aria-labelledby="backup-save-title">
        <h2 id="backup-save-title" className="t-h3">
          {t("phone.backup.save")}
        </h2>
        <p className="mt-2">{t("phone.backup.what")}</p>
        <p className="status-text mt-2">
          {last === undefined
            ? t("phone.backup.never")
            : t("phone.backup.last", {
                date: new Intl.DateTimeFormat(i18n.language, {
                  dateStyle: "long",
                  timeStyle: "short",
                }).format(new Date(last.savedAt)),
                count: backend.booksSinceBackup,
              })}
        </p>
        <button
          type="button"
          className="btn btn--primary btn--block mt-4"
          disabled={progress !== null || backend.isEmpty}
          onClick={() => void save()}
        >
          {t("phone.backup.save")}
        </button>
        {progress === null ? null : (
          <WorkProgress label={t("phone.backup.working")} {...progress} />
        )}
      </section>
      <section className="panel mt-5" aria-labelledby="backup-restore-title">
        <h2 id="backup-restore-title" className="t-h3">
          {t("phone.restore.heading")}
        </h2>
        <p className="mt-2 mb-4">{t("phone.restore.what")}</p>
        <RestoreBackup
          backend={backend}
          onRestored={() => {
            // Every screen read the old books, so the app begins anew.
            window.location.assign("/");
          }}
        />
      </section>
    </section>
  );
}
