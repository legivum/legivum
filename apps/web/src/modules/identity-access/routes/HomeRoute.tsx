import { useState, type ReactNode } from "react";
import { useTranslation } from "react-i18next";
import { Navigate } from "react-router";

import { AuthMessage } from "../components/AuthMessage";
import { AuthPending } from "../components/AuthPending";
import { useAuth } from "../auth/authContext";

// Routes the home address by session state; the signed-in home itself is
// composed by the application from feature modules.
export function HomeRoute({
  authenticated,
}: Readonly<{ authenticated: ReactNode }>) {
  const { status } = useAuth();

  if (status === "loading") {
    return <AuthPending />;
  }
  if (status === "error") {
    return <AuthErrorPanel />;
  }
  if (status === "setup-required") {
    return <Navigate to="/setup" replace />;
  }
  if (status === "unauthenticated") {
    return <Navigate to="/login" replace />;
  }
  return authenticated;
}

function AuthErrorPanel() {
  const { retry, mode, disconnectInstance } = useAuth();
  const { t } = useTranslation();
  const [changingInstance, setChangingInstance] = useState(false);
  const [changeFailed, setChangeFailed] = useState(false);

  return (
    <section className="auth">
      <div className="auth__card text-center">
        <h1 className="t-title">{t("auth.error.title")}</h1>
        <p className="t-muted m-0">{t("auth.error.description")}</p>
        <button type="button" onClick={retry} className="btn btn--primary">
          {t("auth.error.retry")}
        </button>
        {mode === "native" ? (
          <button
            type="button"
            disabled={changingInstance}
            className="btn btn--secondary"
            onClick={() => {
              setChangingInstance(true);
              setChangeFailed(false);
              void disconnectInstance()
                .catch(() => {
                  setChangeFailed(true);
                })
                .finally(() => {
                  setChangingInstance(false);
                });
            }}
          >
            {t("auth.instance.change")}
          </button>
        ) : null}
        {changeFailed ? (
          <AuthMessage>{t("auth.instance.error")}</AuthMessage>
        ) : null}
      </div>
    </section>
  );
}
