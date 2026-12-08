import type { ReactNode } from "react";

// A single card for signing in, first-time setup, password reset and
// connecting to an instance. A small shelf of bindings is the only decoration.
const authShelf = [2, 0, 3, 13, 7] as const;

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
        <span className="auth__shelf" aria-hidden>
          {authShelf.map((cloth) => (
            <span key={cloth} className={`cloth-${String(cloth)}`} />
          ))}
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
