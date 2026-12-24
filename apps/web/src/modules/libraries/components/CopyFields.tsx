import { useTranslation } from "react-i18next";

import {
  copyBindings,
  copyConditions,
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
          <input
            id={`${idPrefix}-condition`}
            list={`${idPrefix}-conditions`}
            value={fields.condition}
            disabled={disabled}
            maxLength={120}
            autoComplete="off"
            onChange={(event) => {
              onChange({ condition: event.target.value });
            }}
            className="input"
          />
          {/* Suggestions; any other words may be typed. */}
          <datalist id={`${idPrefix}-conditions`}>
            {copyConditions.map((condition) => (
              <option
                key={condition}
                value={t(`copy.conditions.${condition}`)}
              />
            ))}
          </datalist>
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
