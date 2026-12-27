import { useTranslation } from "react-i18next";

import {
  copyBindings,
  copyConditions,
  knownCondition,
  type CopyDetailFields,
} from "../copyDetails";

/** What sets one copy apart: its binding, its condition, where it came from. */
export function CopyFields({
  idPrefix,
  fields,
  format,
  disabled = false,
  onChange,
}: Readonly<{
  idPrefix: string;
  fields: CopyDetailFields;
  /** Only a printed book is bound. */
  format: string;
  disabled?: boolean;
  onChange: (change: Partial<CopyDetailFields>) => void;
}>) {
  const { t } = useTranslation();
  const condition = knownCondition(fields.condition);
  const conditionText = (choice: (typeof copyConditions)[number]) =>
    t(`copy.conditions.${choice}`);
  return (
    <>
      <div className="fields fields--2">
        {format === "Print" ? (
          <div className="field">
            <label className="field__label" htmlFor={`${idPrefix}-binding`}>
              {t("copy.binding")}
            </label>
            <select
              id={`${idPrefix}-binding`}
              value={fields.binding}
              disabled={disabled}
              onChange={(event) => {
                onChange({ binding: event.target.value });
              }}
              className="input"
            >
              <option value="">{t("copy.bindingUnknown")}</option>
              {copyBindings.map((binding) => (
                <option key={binding} value={binding}>
                  {t(`copy.bindings.${binding}`)}
                </option>
              ))}
            </select>
          </div>
        ) : null}
        <div className="field">
          <label className="field__label" htmlFor={`${idPrefix}-condition`}>
            {t("copy.condition")}
          </label>
          <select
            id={`${idPrefix}-condition`}
            value={
              condition === null ? fields.condition : conditionText(condition)
            }
            disabled={disabled}
            onChange={(event) => {
              onChange({ condition: event.target.value });
            }}
            className="input"
          >
            <option value="">{t("copy.bindingUnknown")}</option>
            {copyConditions.map((choice) => (
              <option key={choice} value={conditionText(choice)}>
                {conditionText(choice)}
              </option>
            ))}
            {/* Words typed before this was a list stay until another is chosen. */}
            {fields.condition === "" || condition !== null ? null : (
              <option value={fields.condition}>{fields.condition}</option>
            )}
          </select>
        </div>
        <div className="field">
          <label className="field__label" htmlFor={`${idPrefix}-acquired-on`}>
            {t("copy.acquiredOn")}
          </label>
          <input
            id={`${idPrefix}-acquired-on`}
            type="date"
            value={fields.acquiredOn}
            disabled={disabled}
            onChange={(event) => {
              onChange({ acquiredOn: event.target.value });
            }}
            className="input"
          />
        </div>
        <div className="field">
          <label className="field__label" htmlFor={`${idPrefix}-source`}>
            {t("copy.acquisitionSource")}
          </label>
          <input
            id={`${idPrefix}-source`}
            value={fields.acquisitionSource}
            disabled={disabled}
            maxLength={200}
            onChange={(event) => {
              onChange({ acquisitionSource: event.target.value });
            }}
            className="input"
          />
        </div>
      </div>
      <div className="field">
        <label className="field__label" htmlFor={`${idPrefix}-note`}>
          {t("copy.note")}
        </label>
        <textarea
          id={`${idPrefix}-note`}
          value={fields.note}
          disabled={disabled}
          maxLength={2000}
          rows={3}
          onChange={(event) => {
            onChange({ note: event.target.value });
          }}
          className="input"
        />
      </div>
    </>
  );
}
