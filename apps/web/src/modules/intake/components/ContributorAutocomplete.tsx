import { useEffect, useId, useState } from "react";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import {
  activeContributorSegment,
  applyContributorSuggestion,
  findContributorSuggestions,
  type ContributorKind,
} from "../contributorSuggestions";

const inputClass =
  "mt-2 min-h-11 w-full rounded-xl border border-line bg-canvas px-3 text-ink shadow-inner focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand";

export function ContributorAutocomplete({
  client,
  disabled = false,
  id,
  kind,
  label,
  onChange,
  value,
}: Readonly<{
  client: LegivumApiClient;
  disabled?: boolean;
  id: string;
  kind: ContributorKind;
  label: string;
  onChange: (value: string) => void;
  value: string;
}>) {
  const listId = useId();
  const [result, setResult] = useState<
    Readonly<{ query: string; items: readonly string[] }>
  >({ query: "", items: [] });
  const segment =
    kind === "publishers" ? value.trim() : activeContributorSegment(value);
  const suggestions = !disabled && result.query === segment ? result.items : [];

  useEffect(() => {
    if (disabled || Array.from(segment).length < 2) return;

    let current = true;
    const timeout = window.setTimeout(() => {
      void findContributorSuggestions(client, segment, kind).then((items) => {
        if (current) setResult({ query: segment, items });
      });
    }, 250);
    return () => {
      current = false;
      window.clearTimeout(timeout);
    };
  }, [client, disabled, kind, segment]);

  return (
    <div>
      <label className="block text-sm font-semibold" htmlFor={id}>
        {label}
      </label>
      <input
        id={id}
        value={value}
        disabled={disabled}
        onChange={(event) => {
          onChange(event.target.value);
        }}
        autoComplete="off"
        aria-controls={suggestions.length === 0 ? undefined : listId}
        aria-expanded={suggestions.length > 0}
        className={inputClass}
      />
      {suggestions.length === 0 ? null : (
        <ul
          id={listId}
          className="mt-1 overflow-hidden rounded-xl border border-line bg-paper shadow-lg"
        >
          {suggestions.map((suggestion) => (
            <li key={suggestion}>
              <button
                type="button"
                onClick={() => {
                  onChange(
                    kind === "publishers"
                      ? suggestion
                      : applyContributorSuggestion(value, suggestion),
                  );
                  setResult({ query: "", items: [] });
                }}
                className="min-h-11 w-full px-3 text-left text-sm text-ink hover:bg-canvas focus-visible:outline-2 focus-visible:outline-inset focus-visible:outline-brand"
              >
                {suggestion}
              </button>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
