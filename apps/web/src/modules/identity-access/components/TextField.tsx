export function TextField({
  id,
  label,
  type,
  value,
  autoComplete,
  hint,
  disabled = false,
  minLength,
  onChange,
}: {
  id: string;
  label: string;
  type: "text" | "password";
  value: string;
  autoComplete: string;
  hint?: string;
  disabled?: boolean;
  minLength?: number;
  onChange: (value: string) => void;
}) {
  const hintId = hint === undefined ? undefined : `${id}-hint`;

  return (
    <div className="space-y-2">
      <label htmlFor={id} className="block text-sm font-semibold text-ink">
        {label}
      </label>
      <input
        id={id}
        name={id}
        type={type}
        value={value}
        autoComplete={autoComplete}
        required
        disabled={disabled}
        minLength={minLength}
        aria-describedby={hintId}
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
    </div>
  );
}
