import { useEffect, useId, useState } from "react";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import {
  activeContributorSegment,
  applyContributorSuggestion,
  findContributorSuggestions,
  type ContributorKind,
} from "../contributorSuggestions";

const inputClass = "input mt-1.5";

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
  // Names filled in from a catalogue need no suggestions.
  const [typing, setTyping] = useState(false);
  const segment =
    kind === "publishers" ? value.trim() : activeContributorSegment(value);
  const suggestions =
    !disabled && typing && result.query === segment
      ? result.items.filter((item) => item !== segment)
      : [];

  useEffect(() => {
    if (disabled || !typing || Array.from(segment).length < 2) return;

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
  }, [client, disabled, kind, segment, typing]);

  return (
    <div>
      <label className="field__label grid gap-1.5" htmlFor={id}>
        {label}
      </label>
      <input
        id={id}
        value={value}
        disabled={disabled}
        onChange={(event) => {
          setTyping(true);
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
                  setTyping(false);
                  setResult({ query: "", items: [] });
                }}
                className="menu__item"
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
