import type { ReactNode } from "react";

export function AuthMessage({ children }: { children: ReactNode }) {
  return (
    <p role="alert" className="notice notice--error">
      <span>{children}</span>
    </p>
  );
}
