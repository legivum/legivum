import { useState } from "react";
import { useTranslation } from "react-i18next";

import { AuthMessage } from "./AuthMessage";
import { SubmitButton } from "./SubmitButton";
import { TextField } from "./TextField";

export function SetupForm({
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
      className="space-y-6"
      onSubmit={(event) => {
        event.preventDefault();
        onSubmit(username.trim(), password);
      }}
    >
      {errorMessage === undefined ? null : (
        <AuthMessage>{errorMessage}</AuthMessage>
      )}
      <TextField
        id="setup-username"
        label={t("auth.setup.usernameLabel")}
        type="text"
        value={username}
        autoComplete="username"
        disabled={pending}
        onChange={setUsername}
      />
      <TextField
        id="setup-password"
        label={t("auth.setup.passwordLabel")}
        type="password"
        value={password}
        autoComplete="new-password"
        hint={t("auth.setup.passwordHint")}
        disabled={pending}
        minLength={12}
        onChange={setPassword}
      />
      <SubmitButton
        pending={pending}
        idle={t("auth.setup.submit")}
        busy={t("auth.setup.submitting")}
      />
    </form>
  );
}
