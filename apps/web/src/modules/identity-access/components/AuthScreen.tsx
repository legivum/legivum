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
    <section className="mx-auto grid min-h-[calc(100dvh-5rem)] w-full max-w-md content-center px-5 py-12 sm:px-8">
      <div className="w-full">
        <h1 className="font-display text-3xl font-semibold tracking-tight text-ink sm:text-4xl">
          {title}
        </h1>
        {subtitle === undefined ? null : (
          <p className="mt-3 leading-7 text-muted">{subtitle}</p>
        )}
        <div className="mt-8">{children}</div>
      </div>
    </section>
  );
}
