import type { ReactNode } from "react";

// A single centred card for signing in, first-time setup and connecting to an
// instance. The brand mark is the only decoration.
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
        <span className="brand__mark" aria-hidden>
          L
        </span>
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
