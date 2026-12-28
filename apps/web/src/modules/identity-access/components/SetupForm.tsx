import { useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import { AuthMessage } from "./AuthMessage";
import { SubmitButton } from "./SubmitButton";
import { TextField } from "./TextField";

export function SetupForm({
  pending = false,
  errorMessage,
  askCode = false,
  onSubmit,
}: {
  pending?: boolean;
  errorMessage?: string | undefined;
  /** Without a setup link, the code from the server's folder shows the right. */
  askCode?: boolean;
  onSubmit: (username: string, password: string, code: string) => void;
}) {
  const { t } = useTranslation();
  const [code, setCode] = useState("");
  const [username, setUsername] = useState("");
  const [password, setPassword] = useState("");
  const [repeatedPassword, setRepeatedPassword] = useState("");
  const [passwordError, setPasswordError] = useState<string | undefined>();
  const repeatedPasswordRef = useRef<HTMLInputElement>(null);

  return (
    <form
      noValidate
      className="stack"
      onSubmit={(event) => {
        event.preventDefault();
        if (password !== repeatedPassword) {
          setPasswordError(t("auth.setup.passwordMismatch"));
          repeatedPasswordRef.current?.focus();
          return;
        }
        setPasswordError(undefined);
        onSubmit(username.trim(), password, code);
      }}
    >
      {errorMessage === undefined ? null : (
        <AuthMessage>{errorMessage}</AuthMessage>
      )}
      {askCode ? (
        <TextField
          id="setup-code"
          label={t("auth.setup.code.label")}
          type="text"
          value={code}
          autoComplete="off"
          hint={t("auth.setup.code.hint")}
          placeholder="XXXXX-XXXXX-XXXXX-XXXXX"
          disabled={pending}
          onChange={setCode}
        />
      ) : null}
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
        onChange={(value) => {
          setPassword(value);
          setPasswordError(undefined);
        }}
      />
      <TextField
        id="setup-password-repeat"
        label={t("auth.setup.repeatPasswordLabel")}
        type="password"
        value={repeatedPassword}
        autoComplete="new-password"
        disabled={pending}
        minLength={12}
        error={passwordError}
        inputRef={repeatedPasswordRef}
        onChange={(value) => {
          setRepeatedPassword(value);
          setPasswordError(undefined);
        }}
      />
      <SubmitButton
        pending={pending}
        idle={t("auth.setup.submit")}
        busy={t("auth.setup.submitting")}
      />
    </form>
  );
}
