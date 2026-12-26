import { useState, type ReactNode } from "react";
import { useTranslation } from "react-i18next";

import { permissionTextKey } from "../api/accessKeyApi";

export type Access = Readonly<{
  name: string;
  permissions: readonly string[];
  status: "Active" | "Expired" | "Revoked";
  expiresAt: string;
  lastUsedAt: string | null;
}>;

/** One key or one connected assistant, ended with a second click. */
export function AccessRow({
  access,
  detail,
  endLabel = "",
  confirmLabel = "",
  busy = false,
  onEnd,
}: Readonly<{
  access: Access;
  detail: ReactNode;
  endLabel?: string;
  confirmLabel?: string;
  busy?: boolean;
  onEnd?: () => void;
}>) {
  const { t, i18n } = useTranslation();
  const [confirming, setConfirming] = useState(false);
  const date = new Intl.DateTimeFormat(i18n.language, { dateStyle: "medium" });
  const dateTime = new Intl.DateTimeFormat(i18n.language, {
    dateStyle: "medium",
    timeStyle: "short",
  });
  return (
    <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2 py-3.5">
      <div className="min-w-0 flex-1 basis-60">
        <p className="m-0 font-semibold [overflow-wrap:anywhere]">
          {access.name}
        </p>
        <p className="item-row__meta">
          {access.permissions
            .map((permission) =>
              t(`${permissionTextKey(permission)}.name`, {
                defaultValue: permission,
              }),
            )
            .join(" · ")}
        </p>
        <p className="item-row__meta">
          {access.lastUsedAt === null
            ? t("assistants.keys.neverUsed")
            : t("assistants.keys.lastUsed", {
                date: dateTime.format(new Date(access.lastUsedAt)),
              })}{" "}
          ·{" "}
          {t(`assistants.keys.ends.${access.status}`, {
            date: date.format(new Date(access.expiresAt)),
          })}{" "}
          · {detail}
        </p>
      </div>
      {onEnd === undefined ? null : confirming ? (
        <div
          className="row"
          role="group"
          aria-label={t("assistants.keys.confirm", {
            action: confirmLabel,
            name: access.name,
          })}
        >
          <button
            type="button"
            className="btn btn--danger btn--sm"
            disabled={busy}
            autoFocus
            onClick={onEnd}
          >
            {confirmLabel}
          </button>
          <button
            type="button"
            className="btn btn--ghost btn--sm"
            onClick={() => {
              setConfirming(false);
            }}
          >
            {t("assistants.keys.keep")}
          </button>
        </div>
      ) : (
        <button
          type="button"
          className="btn btn--secondary btn--sm"
          disabled={busy}
          aria-label={`${endLabel}: ${access.name}`}
          onClick={() => {
            setConfirming(true);
          }}
        >
          {endLabel}
        </button>
      )}
    </div>
  );
}
