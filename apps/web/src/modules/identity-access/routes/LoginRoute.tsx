import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { Navigate, useLocation, useNavigate } from "react-router";

import { AuthPending } from "../components/AuthPending";
import { AuthScreen } from "../components/AuthScreen";
import { PendingRevocationNote } from "../components/PendingRevocationNote";
import { LoginForm } from "../components/LoginForm";
import { useAuth } from "../auth/authContext";
import { readAuthorizationReturnUrl } from "../auth/authorizationReturnUrl";

export function LoginRoute() {
  const { status, signIn } = useAuth();
  const navigate = useNavigate();
  const location = useLocation();
  const { t } = useTranslation();
  const [pending, setPending] = useState(false);
  const [errorMessage, setErrorMessage] = useState<string | undefined>(
    undefined,
  );
  const authorizationReturnUrl = readAuthorizationReturnUrl(
    location.search,
    window.location.origin,
  );

  // A successful browser login updates the shared auth provider before the
  // submit continuation necessarily resumes. Keep an OAuth authorization
  // request on its protocol path instead of letting the authenticated route
  // guard send it to the application home page.
  useEffect(() => {
    if (status === "authenticated" && authorizationReturnUrl !== null) {
      window.location.replace(authorizationReturnUrl);
    }
  }, [authorizationReturnUrl, status]);

  const handleSubmit = async (username: string, password: string) => {
    setPending(true);
    setErrorMessage(undefined);
    const kind = await signIn(username, password);
    if (kind === "authenticated") {
      if (authorizationReturnUrl === null) {
        await navigate("/", { replace: true });
      }
      return;
    }
    setErrorMessage(
      kind === "invalid"
        ? t("auth.login.invalid")
        : kind === "rateLimited"
          ? t("auth.login.rateLimited")
          : kind === "revocation-pending"
            ? t("auth.session.revocationFailed")
            : t("auth.login.genericError"),
    );
    setPending(false);
  };

  if (status === "loading") {
    return <AuthPending />;
  }
  if (status === "authenticated") {
    if (authorizationReturnUrl !== null) {
      return <AuthPending />;
    }
    return <Navigate to="/" replace />;
  }
  if (status === "setup-required") {
    return <Navigate to="/setup" replace />;
  }
  return (
    <AuthScreen
      title={t("auth.login.title")}
      subtitle={t("auth.login.subtitle")}
    >
      <PendingRevocationNote />
      <LoginForm
        pending={pending}
        errorMessage={errorMessage}
        onSubmit={(username, password) => {
          void handleSubmit(username, password);
        }}
      />
    </AuthScreen>
  );
}
