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
  onChange: (value: string) => void;
}) {
  const hintId = hint === undefined ? undefined : `${id}-hint`;
  const errorId = error === undefined ? undefined : `${id}-error`;
  const describedBy = [hintId, errorId].filter(Boolean).join(" ") || undefined;

  return (
    <div className="space-y-2">
      <label htmlFor={id} className="block text-sm font-semibold text-ink">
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
        aria-describedby={describedBy}
        aria-invalid={error === undefined ? undefined : true}
        onChange={(event) => {
          onChange(event.target.value);
        }}
        className="min-h-11 w-full rounded-xl border border-line bg-paper px-4 text-ink shadow-sm outline-none focus-visible:border-brand focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand disabled:opacity-60"
      />
      {hint === undefined ? null : (
        <p id={hintId} className="text-sm text-muted">
          {hint}
        </p>
      )}
      {error === undefined ? null : (
        <p
          id={errorId}
          role="alert"
          className="text-sm font-semibold text-red-700"
        >
          {error}
        </p>
      )}
    </div>
  );
}
