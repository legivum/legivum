import { useId } from "react";
import { useTranslation } from "react-i18next";

import type { KeyLifetime } from "../api/accessKeyApi";
import type { PermissionArea } from "../permissionAreas";
import type { AccessTermsValue } from "./accessTermsValue";
import { PermissionFields } from "./PermissionFields";

const lifetimes: readonly KeyLifetime[] = [7, 30, 90, 365];

/** What, for how long, and the password: the same for a key and a sign-in. */
export function AccessTerms({
  value,
  areas,
  forDevices = false,
  onChange,
}: Readonly<{
  value: AccessTermsValue;
  areas: readonly PermissionArea[];
  /** A key can also go into a device; only assistants sign in. */
  forDevices?: boolean;
  onChange: (value: AccessTermsValue) => void;
}>) {
  const { t } = useTranslation();
  const id = useId();
  return (
    <>
      <PermissionFields
        areas={areas}
        selected={value.permissions}
        forDevices={forDevices}
        onChange={(permissions) => {
          onChange({ ...value, permissions });
        }}
      />
      <div className="field">
        <label className="field__label" htmlFor={`${id}-lifetime`}>
          {t("assistants.create.lifetime")}
        </label>
        <select
          id={`${id}-lifetime`}
          className="input input--short"
          value={value.lifetime}
          onChange={(event) => {
            onChange({
              ...value,
              lifetime: Number(event.target.value) as KeyLifetime,
            });
          }}
        >
          {lifetimes.map((days) => (
            <option key={days} value={days}>
              {t("assistants.create.days", { count: days })}
            </option>
          ))}
        </select>
      </div>
      <div className="field">
        <label className="field__label" htmlFor={`${id}-password`}>
          {t("assistants.create.password")}
        </label>
        <input
          id={`${id}-password`}
          className="input"
          type="password"
          required
          maxLength={128}
          autoComplete="current-password"
          aria-describedby={`${id}-password-hint`}
          value={value.password}
          onChange={(event) => {
            onChange({ ...value, password: event.target.value });
          }}
        />
        <p id={`${id}-password-hint`} className="field__hint">
          {t("assistants.create.passwordHint")}
        </p>
      </div>
    </>
  );
}
