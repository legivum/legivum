import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { Navigate } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { saveTextFile } from "../../../shared/platform/saveFile";
import { Icon } from "../../../shared/ui/Icon";
import { PageHeader } from "../../../shared/ui/PageHeader";
import { useToast } from "../../../shared/ui/toastContext";
import { useAuth } from "../../identity-access";
import {
  booksFile,
  fileName,
  notesFile,
  readingsFile,
  readOwnLibraries,
  sessionsFile,
  toReadFile,
  type ExportContext,
} from "../exportFiles";

type Libraries = Awaited<ReturnType<typeof readOwnLibraries>>;

const personal = [
  ["readings", readingsFile],
  ["sessions", sessionsFile],
  ["notes", notesFile],
  ["toRead", toReadFile],
] as const;

export function ExportRoute() {
  const { t } = useTranslation();
  const { status, apiClient } = useAuth();
  if (status === "loading")
    return (
      <p role="status" className="pending-state">
        {t("export.loading")}
      </p>
    );
  if (status === "setup-required") return <Navigate to="/setup" replace />;
  if (status === "error") return <Navigate to="/" replace />;
  if (status !== "authenticated") return <Navigate to="/login" replace />;
  return <ExportPage client={apiClient} />;
}

function ExportPage({ client }: Readonly<{ client: LegivumApiClient }>) {
  const { t, i18n } = useTranslation();
  const notify = useToast();
  const [libraries, setLibraries] = useState<Libraries | "loading" | "error">(
    "loading",
  );
  const [working, setWorking] = useState<string | null>(null);

  useEffect(() => {
    let left = false;
    void readOwnLibraries(client)
      .catch(() => "error" as const)
      .then((found) => {
        if (!left) setLibraries(found);
      });
    return () => {
      left = true;
    };
  }, [client]);

  const download = async (
    id: string,
    name: string,
    make: (context: ExportContext) => Promise<string>,
  ) => {
    setWorking(id);
    try {
      const text = await make({ client, t, language: i18n.language });
      if (await saveTextFile(fileName(name, new Date()), "text/csv", text))
        notify(t("export.done"));
    } catch {
      notify(t("export.failed"), undefined, true);
    } finally {
      setWorking(null);
    }
  };

  const row = (
    id: string,
    title: string,
    hint: string,
    name: string,
    make: (context: ExportContext) => Promise<string>,
  ) => (
    <li key={id} className="flex items-center justify-between gap-4 py-3">
      <div className="min-w-0">
        <h3 className="t-h3 wrap-anywhere">{title}</h3>
        <p className="t-small t-muted m-0">{hint}</p>
      </div>
      <button
        type="button"
        className="btn btn--secondary btn--sm flex-none"
        aria-label={t("export.downloadNamed", { name: title })}
        aria-busy={working === id}
        disabled={working !== null}
        onClick={() => void download(id, name, make)}
      >
        <Icon name="arrowDown" size={16} />
        {t(working === id ? "export.working" : "export.download")}
      </button>
    </li>
  );

  return (
    <section className="page page--narrow">
      <PageHeader title={t("export.title")} meta={t("export.description")} />
      <section className="section" aria-labelledby="export-books">
        <h2 id="export-books" className="t-h2">
          {t("export.books")}
        </h2>
        {libraries === "loading" ? (
          <p role="status" className="status-text">
            {t("export.loading")}
          </p>
        ) : libraries === "error" ? (
          <p role="alert" className="status-text">
            {t("export.librariesFailed")}
          </p>
        ) : libraries.length === 0 ? (
          <p className="status-text">{t("export.noLibraries")}</p>
        ) : (
          <ul className="item-list">
            {libraries.map((library) =>
              row(
                library.id,
                library.name,
                t("export.booksHint"),
                `${t("export.files.books")} ${library.name}`,
                (context) => booksFile(context, library.id),
              ),
            )}
          </ul>
        )}
      </section>
      <section className="section" aria-labelledby="export-own">
        <h2 id="export-own" className="t-h2">
          {t("export.own")}
        </h2>
        <ul className="item-list">
          {personal.map(([id, make]) =>
            row(
              id,
              t(`export.${id}.title`),
              t(`export.${id}.hint`),
              t(`export.files.${id}`),
              make,
            ),
          )}
        </ul>
      </section>
      <p className="status-text mt-6">{t("export.notBackup")}</p>
    </section>
  );
}
