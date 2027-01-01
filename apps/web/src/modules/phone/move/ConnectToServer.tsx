import { useState } from "react";
import { useTranslation } from "react-i18next";

import type { LocalBackend } from "../../../local/localBackend";
import type { MoveAccess } from "../../../local/move/moveContext";
import type { MoveServer } from "../../../local/move/mover";
import { Icon } from "../../../shared/ui/Icon";
import { WorkProgress } from "../components/WorkProgress";
import { useSaveBackup } from "../components/useSaveBackup";

type Failure = "signed-out" | "unreachable" | "no-server" | "too-old";

/** First page: the server, and a backup before anything else. */
export function ConnectToServer({
  backend,
  access,
  server,
  onServer,
  onDone,
}: Readonly<{
  backend: LocalBackend;
  access: MoveAccess;
  server: MoveServer | null;
  onServer: (server: MoveServer | null) => void;
  onDone: () => void;
}>) {
  const { t, i18n } = useTranslation();
  const [url, setUrl] = useState("");
  const [allowInsecureHttp, setAllowInsecureHttp] = useState(false);
  const [pending, setPending] = useState(false);
  const [failure, setFailure] = useState<Failure | null>(null);
  const { save, progress } = useSaveBackup(backend);
  const savedAt = backend.profile?.backup?.savedAt;
  const hasBackup = savedAt !== undefined && savedAt >= backend.changedAt;

  const signIn = async () => {
    setPending(true);
    setFailure(null);
    try {
      const found = await access.signIn({ url, allowInsecureHttp });
      if (typeof found === "string") setFailure(found);
      else onServer(found);
    } catch {
      setFailure("unreachable");
    } finally {
      setPending(false);
    }
  };

  return (
    <>
      <section className="panel" aria-labelledby="move-server-title">
        <h2 id="move-server-title" className="t-h3">
          {t("phone.move.server.title")}
        </h2>
        {server === null ? (
          <form
            className="stack mt-3"
            onSubmit={(event) => {
              event.preventDefault();
              void signIn();
            }}
          >
            {failure === null ? null : (
              <p role="alert" className="notice notice--error m-0">
                <span>{t(`phone.move.server.failed.${failure}`)}</span>
              </p>
            )}
            <div className="field">
              <label htmlFor="move-url" className="field__label">
                {t("auth.instance.urlLabel")}
              </label>
              <input
                id="move-url"
                className="input"
                type="url"
                required
                autoComplete="url"
                placeholder="https://books.example.org"
                value={url}
                disabled={pending}
                onChange={(event) => {
                  setUrl(event.target.value);
                }}
              />
            </div>
            {url.startsWith("http:") ? (
              <label className="notice notice--warn flex items-start gap-3">
                <input
                  className="mt-1 size-4 accent-brand"
                  type="checkbox"
                  checked={allowInsecureHttp}
                  disabled={pending}
                  onChange={(event) => {
                    setAllowInsecureHttp(event.target.checked);
                  }}
                />
                <span>
                  <strong className="block">
                    {t("auth.instance.insecureLabel")}
                  </strong>
                  <span className="text-muted">
                    {t("auth.instance.insecureWarning")}
                  </span>
                </span>
              </label>
            ) : null}
            <button
              type="submit"
              className="btn btn--primary btn--block"
              disabled={pending}
            >
              {t(
                pending
                  ? "auth.login.nativeOpening"
                  : "phone.move.server.signIn",
              )}
            </button>
          </form>
        ) : (
          <>
            <p className="mt-2 flex items-start gap-2">
              <span className="mt-0.5 flex-none text-brand">
                <Icon name="check" />
              </span>
              <span className="min-w-0 break-words">
                {t("phone.move.server.connected", {
                  server: new URL(server.origin).host,
                  name: server.username,
                })}
              </span>
            </p>
            <button
              type="button"
              className="btn btn--ghost btn--sm mt-2"
              disabled={pending}
              onClick={() => {
                setPending(true);
                void access
                  .leave()
                  .catch(() => undefined)
                  .then(() => {
                    setPending(false);
                    onServer(null);
                  });
              }}
            >
              {t("phone.move.server.change")}
            </button>
          </>
        )}
      </section>
      <section className="panel mt-5" aria-labelledby="move-backup-title">
        <h2 id="move-backup-title" className="t-h3">
          {t("phone.move.backup.title")}
        </h2>
        <p className="mt-2">{t("phone.move.backup.why")}</p>
        {hasBackup ? (
          <p className="mt-2 flex items-start gap-2">
            <span className="mt-0.5 flex-none text-brand">
              <Icon name="check" />
            </span>
            <span>
              {t("phone.move.backup.saved", {
                date: new Intl.DateTimeFormat(i18n.language, {
                  dateStyle: "long",
                  timeStyle: "short",
                }).format(new Date(savedAt)),
              })}
            </span>
          </p>
        ) : null}
        <button
          type="button"
          className="btn btn--secondary btn--block mt-3"
          disabled={progress !== null}
          onClick={() => void save()}
        >
          {t("phone.backup.save")}
        </button>
        {progress === null ? null : (
          <WorkProgress label={t("phone.backup.working")} {...progress} />
        )}
      </section>
      <button
        type="button"
        className="btn btn--primary btn--block mt-5"
        disabled={server === null || !hasBackup || progress !== null}
        onClick={onDone}
      >
        {t("phone.move.next")}
      </button>
      {server === null || !hasBackup ? (
        <p className="field__hint mt-2">{t("phone.move.nextHint")}</p>
      ) : null}
    </>
  );
}
