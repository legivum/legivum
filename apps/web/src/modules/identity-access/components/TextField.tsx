import type { Ref } from "react";

export function TextField({
  id,
  label,
  type,
  value,
  autoComplete,
  hint,
  error,
  inputRef,
  disabled = false,
  minLength,
  placeholder,
  onChange,
}: {
  id: string;
  label: string;
  type: "text" | "password" | "url";
  value: string;
  autoComplete: string;
  hint?: string;
  error?: string | undefined;
  inputRef?: Ref<HTMLInputElement>;
  disabled?: boolean;
  minLength?: number;
  placeholder?: string;
  onChange: (value: string) => void;
}) {
  const hintId = hint === undefined ? undefined : `${id}-hint`;
  const errorId = error === undefined ? undefined : `${id}-error`;
  const describedBy = [hintId, errorId].filter(Boolean).join(" ") || undefined;

  return (
    <div className="field">
      <label htmlFor={id} className="field__label">
        {label}
      </label>
      <input
        ref={inputRef}
        id={id}
        name={id}
        type={type}
        value={value}
        autoComplete={autoComplete}
        required
        disabled={disabled}
        minLength={minLength}
        placeholder={placeholder}
        aria-describedby={describedBy}
        aria-invalid={error === undefined ? undefined : true}
        onChange={(event) => {
          onChange(event.target.value);
        }}
        className="input"
      />
      {hint === undefined ? null : (
        <p id={hintId} className="field__hint">
          {hint}
        </p>
      )}
      {error === undefined ? null : (
        <p id={errorId} role="alert" className="field__error">
          {error}
        </p>
      )}
    </div>
  );
}
