import { useState } from "react";
import { useTranslation } from "react-i18next";

import {
  checkBackup,
  NewerBackup,
  type CheckedBackup,
} from "../../../local/backup/backup";
import { nativeBackupFile } from "../../../local/backup/nativeBackupFile";
import { DamagedFile } from "../../../local/backup/zip";
import type { LocalBackend } from "../../../local/localBackend";
import { Dialog } from "../../../shared/ui/Dialog";
import { WorkProgress } from "./WorkProgress";

type State =
  | { readonly kind: "idle" }
  | {
      readonly kind: "checking" | "restoring";
      readonly done: number;
      readonly all: number;
    }
  | { readonly kind: "checked"; readonly backup: CheckedBackup }
  | {
      readonly kind: "failed";
      readonly reason: "damaged" | "newer" | "unread" | "unchanged";
    };

/**
 * Chooses a backup file, checks all of it, says what is in it and what it would
 * replace, and only then changes anything.
 */
export function RestoreBackup({
  backend,
  onRestored,
}: Readonly<{ backend: LocalBackend; onRestored: () => void }>) {
  const { t, i18n } = useTranslation();
  const [state, setState] = useState<State>({ kind: "idle" });
  const busy = state.kind === "checking" || state.kind === "restoring";

  const choose = async () => {
    try {
      if (!(await nativeBackupFile.pick())) return;
      setState({ kind: "checking", done: 0, all: 1 });
      const backup = await checkBackup(
        await nativeBackupFile.open(),
        (done, all) => {
          setState({ kind: "checking", done, all });
        },
      );
      setState({ kind: "checked", backup });
    } catch (error) {
      setState({
        kind: "failed",
        reason:
          error instanceof NewerBackup
            ? "newer"
            : error instanceof DamagedFile
              ? "damaged"
              : "unread",
      });
    }
  };

  const restore = async (backup: CheckedBackup) => {
    setState({ kind: "restoring", done: 0, all: 1 });
    try {
      await backend.restore(backup, (done, all) => {
        setState({ kind: "restoring", done, all });
      });
    } catch {
      setState({ kind: "failed", reason: "unchanged" });
      return;
    }
    await nativeBackupFile.discard().catch(() => undefined);
    onRestored();
  };

  const cancel = () => {
    setState({ kind: "idle" });
    void nativeBackupFile.discard().catch(() => undefined);
  };

  return (
    <>
      {/* Above the button: below it, the tab bar can hide the message. */}
      {state.kind === "failed" ? (
        <p role="alert" className="notice notice--error mb-3">
          <span>{t(`phone.restore.failed.${state.reason}`)}</span>
        </p>
      ) : null}
      <button
        type="button"
        className="btn btn--secondary btn--block"
        disabled={busy}
        onClick={() => void choose()}
      >
        {t("phone.restore.choose")}
      </button>
      {busy ? (
        <WorkProgress
          label={t(`phone.restore.${state.kind}`)}
          done={state.done}
          all={state.all}
        />
      ) : null}
      {state.kind === "checked" ? (
        <Dialog title={t("phone.restore.title")} onClose={cancel}>
          <div className="stack">
            <p className="m-0">
              {t("phone.restore.found", {
                date: new Intl.DateTimeFormat(i18n.language, {
                  dateStyle: "long",
                  timeStyle: "short",
                }).format(new Date(state.backup.summary.savedAt)),
                books: t("phone.books", { count: state.backup.summary.books }),
                pictures: t("phone.pictures", {
                  count: state.backup.summary.pictures,
                }),
              })}
            </p>
            {backend.isEmpty ? null : (
              <p className="notice notice--warn m-0">
                <span>
                  {t("phone.restore.replaces", {
                    books: t("phone.books", { count: backend.counts.books }),
                  })}
                </span>
              </p>
            )}
            <div className="flex flex-wrap justify-end gap-3">
              <button
                type="button"
                className="btn btn--secondary"
                onClick={cancel}
              >
                {t("phone.restore.cancel")}
              </button>
              <button
                type="button"
                className={
                  backend.isEmpty ? "btn btn--primary" : "btn btn--danger"
                }
                onClick={() => void restore(state.backup)}
              >
                {t(
                  backend.isEmpty
                    ? "phone.restore.confirm"
                    : "phone.restore.confirmReplace",
                )}
              </button>
            </div>
          </div>
        </Dialog>
      ) : null}
    </>
  );
}
