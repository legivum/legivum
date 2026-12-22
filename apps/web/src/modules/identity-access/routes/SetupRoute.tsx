import { useState } from "react";
import { useTranslation } from "react-i18next";
import { Navigate, useNavigate } from "react-router";

import { AuthPending } from "../components/AuthPending";
import { AuthScreen } from "../components/AuthScreen";
import { PendingRevocationNote } from "../components/PendingRevocationNote";
import { SetupForm } from "../components/SetupForm";
import { useAuth } from "../auth/authContext";

export function SetupRoute() {
  const { status, setupTokenPresent, completeSetup } = useAuth();
  const navigate = useNavigate();
  const { t } = useTranslation();
  const [pending, setPending] = useState(false);
  const [errorMessage, setErrorMessage] = useState<string | undefined>(
    undefined,
  );

  const handleSubmit = async (username: string, password: string) => {
    setPending(true);
    setErrorMessage(undefined);
    const kind = await completeSetup(username, password);
    if (kind === "authenticated") {
      await navigate("/", { replace: true });
      return;
    }
    setErrorMessage(
      kind === "invalid"
        ? t("auth.setup.invalid")
        : kind === "revocation-pending"
          ? t("auth.session.revocationFailed")
          : t("auth.setup.genericError"),
    );
    setPending(false);
  };

  if (status === "loading") {
    return <AuthPending />;
  }
  if (status === "authenticated") {
    return <Navigate to="/" replace />;
  }
  if (status === "unauthenticated") {
    return <Navigate to="/login" replace />;
  }
  if (!setupTokenPresent) {
    return (
      <AuthScreen
        title={t("auth.setup.missing.title")}
        subtitle={t("auth.setup.missing.description")}
      >
        <p className="field__hint">{t("auth.setup.missing.hint")}</p>
      </AuthScreen>
    );
  }

  return (
    <AuthScreen
      title={t("auth.setup.title")}
      subtitle={t("auth.setup.subtitle")}
    >
      <PendingRevocationNote />
      <SetupForm
        pending={pending}
        errorMessage={errorMessage}
        onSubmit={(username, password) => {
          void handleSubmit(username, password);
        }}
      />
    </AuthScreen>
  );
}
