import { useTranslation } from "react-i18next";
import { Navigate } from "react-router";

import type { LocalBackend } from "../../../local/localBackend";
import { useLocalBackend } from "../../../local/localBackendContext";
import { PageHeader } from "../../../shared/ui/PageHeader";
import { RestoreBackup } from "../components/RestoreBackup";
import { useSaveBackup } from "../components/useSaveBackup";
import { WorkProgress } from "../components/WorkProgress";

export function BackupRoute() {
  const backend = useLocalBackend();
  return backend === null ? (
    <Navigate to="/" replace />
  ) : (
    <BackupPage backend={backend} />
  );
}

function BackupPage({ backend }: Readonly<{ backend: LocalBackend }>) {
  const { t, i18n } = useTranslation();
  const { save, progress } = useSaveBackup(backend);
  const last = backend.profile?.backup;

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
        {backend.data.all("move").length > 0 ? (
          <p className="notice m-0">
            <span>{t("phone.restore.whileMoving")}</span>
          </p>
        ) : (
          <RestoreBackup
            backend={backend}
            onRestored={() => {
              // Every screen read the old books, so the app begins anew.
              window.location.assign("/");
            }}
          />
        )}
      </section>
    </section>
  );
}
