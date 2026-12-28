import { useId } from "react";
import { useTranslation } from "react-i18next";

import {
  choiceOf,
  choose,
  namedAreas,
  presetsOf,
  sameChoice,
  type AreaName,
  type PermissionArea,
  type Permissions,
} from "../permissionAreas";

const describedChanges = ["categories", "to-read"] as const;

function describesChange(
  name: AreaName,
): name is (typeof describedChanges)[number] {
  return (describedChanges as readonly string[]).includes(name);
}

/** What a program may do: each area is off, seen, or seen and changed. */
export function PermissionFields({
  areas,
  selected,
  onChange,
}: Readonly<{
  areas: readonly PermissionArea[];
  selected: Permissions;
  onChange: (selected: Permissions) => void;
}>) {
  const { t } = useTranslation();
  const id = useId();
  const offered = namedAreas(areas);
  const presets = presetsOf(offered);
  return (
    <fieldset className="field m-0 min-w-0 border-0 p-0">
      <legend className="field__label p-0">
        {t("assistants.permissions.label")}
      </legend>
      {presets.length === 0 ? null : (
        <div
          className="segmented mt-1.5 justify-self-start"
          role="group"
          aria-label={t("assistants.permissions.quick")}
        >
          {presets.map((preset) => (
            <button
              key={preset.name}
              type="button"
              aria-pressed={sameChoice(preset.permissions, selected)}
              onClick={() => {
                onChange(preset.permissions);
              }}
            >
              {t(`assistants.permissions.presets.${preset.name}`)}
            </button>
          ))}
        </div>
      )}
      <ul className="item-list">
        {offered.map((area) => {
          const choice = choiceOf(selected, area);
          const areaId = `${id}-${area.name}`;
          return (
            <li
              key={area.name}
              className="flex flex-col gap-2 py-3 sm:flex-row sm:items-center sm:justify-between sm:gap-4"
            >
              <div className="min-w-0">
                <p id={areaId} className="m-0 font-semibold">
                  {t(`assistants.permissions.areas.${area.name}.name`)}{" "}
                  {area.isSensitive ? (
                    <span className="marker marker--warn">
                      {t("assistants.permissions.sensitive")}
                    </span>
                  ) : null}
                </p>
                <p id={`${areaId}-hint`} className="field__hint">
                  {t(`assistants.permissions.areas.${area.name}.hint`)}
                  {choice === "change" && describesChange(area.name)
                    ? ` ${t(`assistants.permissions.changes.${area.name}`)}`
                    : null}
                </p>
              </div>
              <div
                className="segmented shrink-0 self-start sm:self-center"
                role="group"
                aria-labelledby={areaId}
                aria-describedby={`${areaId}-hint`}
              >
                {(area.change.length === 0
                  ? (["off", "see"] as const)
                  : (["off", "see", "change"] as const)
                ).map((option) => (
                  <button
                    key={option}
                    type="button"
                    aria-pressed={choice === option}
                    onClick={() => {
                      onChange(choose(selected, offered, area, option));
                    }}
                  >
                    {t(`assistants.permissions.${option}`)}
                  </button>
                ))}
              </div>
            </li>
          );
        })}
      </ul>
      <p className="field__hint">{t("assistants.permissions.never")}</p>
    </fieldset>
  );
}
