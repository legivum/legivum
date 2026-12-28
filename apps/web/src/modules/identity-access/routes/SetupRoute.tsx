import { useState } from "react";
import { useTranslation } from "react-i18next";
import { Navigate, useNavigate } from "react-router";

import { AuthPending } from "../components/AuthPending";
import { AuthScreen } from "../components/AuthScreen";
import { PendingRevocationNote } from "../components/PendingRevocationNote";
import { SetupForm } from "../components/SetupForm";
import { UnencryptedNote } from "../components/UnencryptedNote";
import { useAuth } from "../auth/authContext";

export function SetupRoute() {
  const {
    status,
    setupTokenPresent,
    setupCodeAccepted,
    completeSetup,
    pendingRevocation,
  } = useAuth();
  const askCode = !setupTokenPresent && setupCodeAccepted;
  const navigate = useNavigate();
  const { t } = useTranslation();
  const [pending, setPending] = useState(false);
  const [errorMessage, setErrorMessage] = useState<string | undefined>(
    undefined,
  );

  const [refused, setRefused] = useState(false);
  // Once the earlier session is closed, its error no longer applies.
  const revocationFailed = refused && pendingRevocation === "pending";

  const handleSubmit = async (
    username: string,
    password: string,
    code: string,
  ) => {
    setPending(true);
    setErrorMessage(undefined);
    setRefused(false);
    const kind = await completeSetup(username, password, code);
    if (kind === "authenticated") {
      await navigate("/", { replace: true });
      return;
    }
    if (kind === "revocation-pending") setRefused(true);
    else
      setErrorMessage(
        kind === "invalid"
          ? t(askCode ? "auth.setup.code.invalid" : "auth.setup.invalid")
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
  if (!setupTokenPresent && !setupCodeAccepted) {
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
      <UnencryptedNote />
      {revocationFailed ? null : <PendingRevocationNote />}
      <SetupForm
        askCode={askCode}
        pending={pending}
        errorMessage={
          revocationFailed ? t("auth.session.revocationFailed") : errorMessage
        }
        onSubmit={(username, password, code) => {
          void handleSubmit(username, password, code);
        }}
      />
    </AuthScreen>
  );
}
