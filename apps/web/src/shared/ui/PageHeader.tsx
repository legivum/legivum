import type { ReactNode } from "react";

export function PageHeader({
  context,
  title,
  description,
  actions,
}: Readonly<{
  context?: string;
  title: string;
  description?: string;
  actions?: ReactNode;
}>) {
  return (
    <header className="page-header">
      <div className="page-header__copy">
        {context === undefined ? null : (
          <p className="page-context">{context}</p>
        )}
        <h1 className="page-title">{title}</h1>
        {description === undefined ? null : (
          <p className="page-description">{description}</p>
        )}
      </div>
      {actions === undefined ? null : (
        <div className="page-header__actions">{actions}</div>
      )}
    </header>
  );
}
