import { useSyncExternalStore } from "react";

/** `undecided`: nobody was asked yet, so nothing leaves the phone. */
export type LookupChoice = "undecided" | "on" | "off";

// Of this phone, not of the books: a backup does not carry it elsewhere.
const KEY = "legivum.bookLookups";
const listeners = new Set<() => void>();
// Where nothing can be stored the answer holds until the app is closed.
let unstored: LookupChoice | null = null;

export function readLookupChoice(): LookupChoice {
  if (unstored !== null) return unstored;
  try {
    const stored = window.localStorage.getItem(KEY);
    return stored === "on" || stored === "off" ? stored : "undecided";
  } catch {
    return "undecided";
  }
}

export function storeLookupChoice(choice: LookupChoice): void {
  try {
    if (choice === "undecided") window.localStorage.removeItem(KEY);
    else window.localStorage.setItem(KEY, choice);
    unstored = null;
  } catch {
    unstored = choice;
  }
  for (const changed of listeners) changed();
}

export const useLookupChoice = () =>
  useSyncExternalStore((changed) => {
    listeners.add(changed);
    return () => listeners.delete(changed);
  }, readLookupChoice);
