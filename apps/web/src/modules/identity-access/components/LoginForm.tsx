import { useState } from "react";
import { useTranslation } from "react-i18next";

import { AuthMessage } from "./AuthMessage";
import { SubmitButton } from "./SubmitButton";
import { TextField } from "./TextField";

export function LoginForm({
  pending = false,
  errorMessage,
  onSubmit,
}: {
  pending?: boolean;
  errorMessage?: string | undefined;
  onSubmit: (username: string, password: string) => void;
}) {
  const { t } = useTranslation();
  const [username, setUsername] = useState("");
  const [password, setPassword] = useState("");

  return (
    <form
      noValidate
      className="stack"
      onSubmit={(event) => {
        event.preventDefault();
        onSubmit(username.trim(), password);
      }}
    >
      {errorMessage === undefined ? null : (
        <AuthMessage>{errorMessage}</AuthMessage>
      )}
      <TextField
        id="login-username"
        label={t("auth.login.usernameLabel")}
        type="text"
        value={username}
        autoComplete="username"
        disabled={pending}
        onChange={setUsername}
      />
      <TextField
        id="login-password"
        label={t("auth.login.passwordLabel")}
        type="password"
        value={password}
        autoComplete="current-password"
        disabled={pending}
        onChange={setPassword}
      />
      <SubmitButton
        pending={pending}
        idle={t("auth.login.submit")}
        busy={t("auth.login.submitting")}
      />
      <p className="field__hint">{t("auth.login.forgot")}</p>
    </form>
  );
}
