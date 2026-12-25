import type { ReactNode } from "react";

import { BrandMark } from "../../../shared/ui/BrandMark";

// A single card for signing in, first-time setup, password reset and
// connecting to an instance. The turtle is the only decoration.

export function AuthScreen({
  title,
  subtitle,
  children,
}: {
  title: string;
  subtitle?: string;
  children: ReactNode;
}) {
  return (
    <section className="auth">
      <div className="auth__card">
        <BrandMark className="auth__mark" />
        <div>
          <h1 className="t-title">{title}</h1>
          {subtitle === undefined ? null : (
            <p className="t-muted mt-2 mb-0">{subtitle}</p>
          )}
        </div>
        <div className="panel">{children}</div>
      </div>
    </section>
  );
}
