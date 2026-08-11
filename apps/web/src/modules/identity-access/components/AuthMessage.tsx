import type { ReactNode } from "react";

export function AuthMessage({ children }: { children: ReactNode }) {
  return (
    <p
      role="alert"
      className="rounded-xl border border-accent/60 bg-accent-soft/40 px-4 py-3 text-sm font-medium text-ink"
    >
      {children}
    </p>
  );
}
