import { useState } from "react";
import { useTranslation } from "react-i18next";
import { Link, Navigate } from "react-router";

import { useLocalBackend } from "../../../local/localBackendContext";
import { Icon, type IconName } from "../../../shared/ui/Icon";
import { PageHeader } from "../../../shared/ui/PageHeader";
import { useToast } from "../../../shared/ui/toastContext";

const gains: readonly (readonly [string, IconName])[] = [
  ["details", "scan"],
  ["together", "users"],
  ["devices", "tablet"],
  ["organize", "tag"],
  ["assistants", "key"],
];

/** The one place that tells somebody without a server what one would add. */
export function WithServerRoute() {
  const { t } = useTranslation();
  const backend = useLocalBackend();
  const notify = useToast();
  const [leaving, setLeaving] = useState(false);
  if (backend === null) return <Navigate to="/" replace />;

  const leave = () => {
    setLeaving(true);
    backend.leave().then(
      () => {
        window.location.assign("/");
      },
      () => {
        setLeaving(false);
        notify(t("phone.server.leaveFailed"), undefined, true);
      },
    );
  };

  return (
    <section className="page page--narrow">
      <PageHeader
        title={t("phone.server.title")}
        meta={t("phone.server.subtitle")}
      />
      <ul className="item-list">
        {gains.map(([name, icon]) => (
          <li key={name} className="flex items-start gap-3 py-3">
            <span className="mt-0.5 flex-none text-muted">
              <Icon name={icon} />
            </span>
            <span>
              <strong className="block">
                {t(`phone.server.gains.${name}.title`)}
              </strong>
              <span className="t-small t-muted">
                {t(`phone.server.gains.${name}.text`)}
              </span>
            </span>
          </li>
        ))}
      </ul>
      <section className="section" aria-labelledby="server-move-title">
        <h2 id="server-move-title" className="t-h2">
          {t("phone.server.move.title")}
        </h2>
        {backend.isEmpty ? (
          <>
            <p className="mt-2">{t("phone.server.move.empty")}</p>
            <button
              type="button"
              className="btn btn--secondary mt-3"
              disabled={leaving}
              onClick={leave}
            >
              {t("phone.server.move.choose")}
            </button>
          </>
        ) : (
          <>
            <p className="mt-2">{t("phone.server.move.how")}</p>
            <Link to="/move" className="btn btn--primary mt-3">
              {t("phone.server.move.start")}
            </Link>
          </>
        )}
        <p className="t-small mt-4">
          {t("phone.server.install")}{" "}
          <a
            className="link"
            href="https://github.com/legivum/legivum#readme"
            target="_blank"
            rel="noreferrer"
          >
            github.com/legivum/legivum
          </a>
        </p>
      </section>
      <Link to="/" className="btn btn--ghost mt-6">
        {t("phone.server.back")}
      </Link>
    </section>
  );
}
