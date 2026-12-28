import { useId } from "react";
import { useTranslation } from "react-i18next";

import { useToast } from "../../../shared/ui/toastContext";
import { copyText } from "../../../shared/platform/copyText";

/** A value to take elsewhere: selectable, and copied with one button. */
export function CopyField({
  label,
  value,
  hint,
  multiline = false,
}: Readonly<{
  label: string;
  value: string;
  hint?: string | undefined;
  multiline?: boolean;
}>) {
  const { t } = useTranslation();
  const notify = useToast();
  const id = useId();
  const hintId = hint === undefined ? undefined : `${id}-hint`;
  const shared = {
    id,
    readOnly: true,
    value,
    spellCheck: false,
    "aria-describedby": hintId,
    className: "input font-mono text-sm",
    onFocus: (event: { currentTarget: { select: () => void } }) => {
      event.currentTarget.select();
    },
  };
  return (
    <div className="field">
      <label className="field__label" htmlFor={id}>
        {label}
      </label>
      {multiline ? (
        <textarea {...shared} rows={5} />
      ) : (
        <input {...shared} type="text" />
      )}
      {hint === undefined ? null : (
        <p id={hintId} className="field__hint">
          {hint}
        </p>
      )}
      <div>
        <button
          type="button"
          className="btn btn--secondary btn--sm"
          aria-label={t("assistants.copyLabel", { label })}
          onClick={() => {
            copyText(value).then(
              () => {
                notify(t("assistants.copied"));
              },
              () => {
                notify(t("assistants.copyFailed"), undefined, true);
              },
            );
          }}
        >
          {t("assistants.copy")}
        </button>
      </div>
    </div>
  );
}
