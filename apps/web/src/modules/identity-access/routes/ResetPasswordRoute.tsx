import { useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import { completePasswordReset } from "../api/identityApi";
import { clearResetToken, readResetToken } from "../auth/resetToken";
import { AuthMessage } from "../components/AuthMessage";
import { AuthScreen } from "../components/AuthScreen";
import { SubmitButton } from "../components/SubmitButton";
import { TextField } from "../components/TextField";

// Sets a new password from a one-time link issued on the server console. The
// reset ends every session, so success sends the reader to sign in again.
export function ResetPasswordRoute() {
  const { t } = useTranslation();
  const [credential] = useState(readResetToken);
  const [password, setPassword] = useState("");
  const [repeated, setRepeated] = useState("");
  const [mismatch, setMismatch] = useState<string | undefined>();
  const [weak, setWeak] = useState<string | undefined>();
  const passwordRef = useRef<HTMLInputElement>(null);
  const [pending, setPending] = useState(false);
  const [message, setMessage] = useState<string | undefined>();
  const [done, setDone] = useState(false);
  const repeatedRef = useRef<HTMLInputElement>(null);

  if (done) {
    return (
      <AuthScreen
        title={t("auth.reset.done.title")}
        subtitle={t("auth.reset.done.description")}
      >
        {/* A full navigation reloads the session state the reset ended. */}
        <a href="/login" className="btn btn--primary btn--block">
          {t("auth.reset.done.signIn")}
        </a>
      </AuthScreen>
    );
  }

  if (credential === null) {
    return (
      <AuthScreen
        title={t("auth.reset.missing.title")}
        subtitle={t("auth.reset.missing.description")}
      >
        <p className="field__hint">{t("auth.reset.missing.hint")}</p>
        <a href="/login" className="btn btn--secondary btn--block mt-4">
          {t("auth.reset.done.signIn")}
        </a>
      </AuthScreen>
    );
  }

  const submit = async () => {
    if (password.length < 12 || password.length > 128) {
      setWeak(t("auth.reset.weakPassword"));
      passwordRef.current?.focus();
      return;
    }
    setWeak(undefined);
    if (password !== repeated) {
      setMismatch(t("auth.setup.passwordMismatch"));
      repeatedRef.current?.focus();
      return;
    }
    setMismatch(undefined);
    setPending(true);
    setMessage(undefined);
    const outcome = await completePasswordReset(credential, password);
    if (outcome === "reset") {
      clearResetToken();
      setDone(true);
      return;
    }
    if (outcome === "weak-password") {
      setWeak(t("auth.reset.weakPassword"));
      passwordRef.current?.focus();
      setPending(false);
      return;
    }
    setMessage(
      outcome === "invalid"
        ? t("auth.reset.invalid")
        : outcome === "rate-limited"
          ? t("auth.reset.rateLimited")
          : t("auth.setup.genericError"),
    );
    setPending(false);
  };

  return (
    <AuthScreen
      title={t("auth.reset.title")}
      subtitle={t("auth.reset.subtitle")}
    >
      <form
        noValidate
        className="stack"
        onSubmit={(event) => {
          event.preventDefault();
          void submit();
        }}
      >
        {message === undefined ? null : <AuthMessage>{message}</AuthMessage>}
        <TextField
          id="reset-password"
          label={t("auth.reset.passwordLabel")}
          type="password"
          value={password}
          autoComplete="new-password"
          hint={t("auth.setup.passwordHint")}
          disabled={pending}
          minLength={12}
          error={weak}
          inputRef={passwordRef}
          onChange={(value) => {
            setPassword(value);
            setMismatch(undefined);
            setWeak(undefined);
          }}
        />
        <TextField
          id="reset-password-repeat"
          label={t("auth.reset.repeatLabel")}
          type="password"
          value={repeated}
          autoComplete="new-password"
          disabled={pending}
          minLength={12}
          error={mismatch}
          inputRef={repeatedRef}
          onChange={(value) => {
            setRepeated(value);
            setMismatch(undefined);
          }}
        />
        <SubmitButton
          pending={pending}
          idle={t("auth.reset.submit")}
          busy={t("auth.reset.submitting")}
        />
      </form>
    </AuthScreen>
  );
}
