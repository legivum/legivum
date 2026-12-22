import { useState } from "react";
import { useTranslation } from "react-i18next";

import type { EraseLocalDataOutcome } from "../../../offline/offlineDataContext";
import { Dialog } from "../../../shared/ui/Dialog";

// Confirms deleting this account's saved copy from the device. The number of
// changes that would be lost is part of the question, so if it grew meanwhile
// the reader is asked again.
export function DeleteLocalDataDialog({
  unsyncedCount,
  offline = false,
  onClose,
  onConfirm,
  onDeleted,
}: Readonly<{
  unsyncedCount: number;
  /** Without a confirmed session, deleting the copy also ends it. */
  offline?: boolean;
  onClose: () => void;
  onConfirm: (confirmedCount: number) => Promise<EraseLocalDataOutcome>;
  onDeleted: () => void;
}>) {
  const { t } = useTranslation();
  const [count, setCount] = useState(unsyncedCount);
  const [pending, setPending] = useState(false);
  const [problem, setProblem] = useState<
    "changed" | "blocked" | "failed" | null
  >(null);

  const confirm = async () => {
    setPending(true);
    setProblem(null);
    const outcome = await onConfirm(count).catch(() => ({
      kind: "failed" as const,
    }));
    setPending(false);
    if (outcome.kind === "erased") {
      onDeleted();
      return;
    }
    if (outcome.kind === "changed") setCount(outcome.count);
    setProblem(outcome.kind);
  };

  return (
    <Dialog
      title={t("auth.deleteData.title")}
      onClose={onClose}
      closeDisabled={pending}
    >
      <div className="stack">
        <p className="m-0">
          {t(
            offline
              ? "auth.deleteData.descriptionOffline"
              : "auth.deleteData.description",
          )}
        </p>
        {count > 0 ? (
          <p className="notice notice--warn">
            <span>{t("auth.deleteData.unsynced", { count })}</span>
          </p>
        ) : null}
        {problem === null ? null : (
          <p role="alert" className="notice notice--error">
            <span>{t(`auth.deleteData.${problem}`)}</span>
          </p>
        )}
        <div className="flex flex-wrap justify-end gap-3">
          <button
            type="button"
            className="btn btn--secondary"
            disabled={pending}
            onClick={onClose}
          >
            {problem === "blocked"
              ? t("ui.close")
              : t("auth.deleteData.cancel")}
          </button>
          {problem === "blocked" ? null : (
            <button
              type="button"
              className="btn btn--danger"
              disabled={pending}
              onClick={() => void confirm()}
            >
              {pending
                ? t("auth.deleteData.deleting")
                : t("auth.deleteData.confirm")}
            </button>
          )}
        </div>
      </div>
    </Dialog>
  );
}
