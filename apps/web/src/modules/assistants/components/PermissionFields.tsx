import { useId } from "react";
import { useTranslation } from "react-i18next";

import {
  assistantPermissions,
  permissionTextKey,
  type AssistantPermission,
} from "../api/accessKeyApi";

/**
 * What an assistant may do. Places, notes and changing the list are off until
 * chosen, and a list that may be changed can always be seen.
 */
export function PermissionFields({
  selected,
  offered = assistantPermissions,
  onChange,
}: Readonly<{
  selected: ReadonlySet<AssistantPermission>;
  offered?: readonly AssistantPermission[];
  onChange: (selected: ReadonlySet<AssistantPermission>) => void;
}>) {
  const { t } = useTranslation();
  const id = useId();
  return (
    <fieldset className="field m-0 border-0 p-0">
      <legend className="field__label p-0">
        {t("assistants.permissions.label")}
      </legend>
      {offered.map((permission) => {
        const inputId = `${id}-${permission.replace(":", "-")}`;
        return (
          <div key={permission}>
            <label className="choice" htmlFor={inputId}>
              <input
                id={inputId}
                type="checkbox"
                checked={selected.has(permission)}
                aria-describedby={`${inputId}-hint`}
                onChange={(event) => {
                  const next = new Set(selected);
                  if (event.target.checked) {
                    next.add(permission);
                    if (permission === "lists:write") next.add("lists:read");
                  } else {
                    next.delete(permission);
                    if (permission === "lists:read") next.delete("lists:write");
                  }
                  onChange(next);
                }}
              />
              {t(`${permissionTextKey(permission)}.name`)}
            </label>
            <p id={`${inputId}-hint`} className="field__hint ps-7">
              {t(`${permissionTextKey(permission)}.hint`)}
            </p>
          </div>
        );
      })}
    </fieldset>
  );
}
