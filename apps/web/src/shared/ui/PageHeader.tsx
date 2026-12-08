import type { ReactNode } from "react";
import { useTranslation } from "react-i18next";
import { Link } from "react-router";

export type Crumb = Readonly<{
  label: string;
  to: string;
  state?: unknown;
}>;

// Page heading with an optional breadcrumb trail. `book` titles (library and
// book names) use the serif book voice; interface titles use the sans voice.
export function PageHeader({
  crumbs,
  title,
  book,
  meta,
  actions,
}: Readonly<{
  crumbs?: readonly Crumb[] | undefined;
  title: ReactNode;
  book?: boolean | undefined;
  meta?: ReactNode | undefined;
  actions?: ReactNode | undefined;
}>) {
  return (
    <header className="page-head">
      {crumbs === undefined || crumbs.length === 0 ? null : (
        <Breadcrumbs crumbs={crumbs} />
      )}
      <div className="page-head__row">
        <div className="page-head__title">
          <h1 className={book === true ? "t-title serif" : "t-title"}>
            {title}
          </h1>
          {meta === undefined ? null : (
            <p className="page-head__meta">{meta}</p>
          )}
        </div>
        {actions === undefined ? null : (
          <div className="page-head__actions">{actions}</div>
        )}
      </div>
    </header>
  );
}

export function Breadcrumbs({
  crumbs,
}: Readonly<{ crumbs: readonly Crumb[] }>) {
  const { t } = useTranslation();
  return (
    <nav aria-label={t("ui.breadcrumb")}>
      <ol className="crumbs">
        {crumbs.map((crumb) => (
          <li key={crumb.to}>
            <Link to={crumb.to} state={crumb.state}>
              {crumb.label}
            </Link>
          </li>
        ))}
      </ol>
    </nav>
  );
}
