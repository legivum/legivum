import type { ReactNode } from "react";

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
    <section className="auth-screen">
      <div className="auth-screen__intro">
        <span className="auth-screen__mark" aria-hidden>
          L
        </span>
        <h1>{title}</h1>
        {subtitle === undefined ? null : <p>{subtitle}</p>}
      </div>
      <div className="auth-screen__body">{children}</div>
    </section>
  );
}
