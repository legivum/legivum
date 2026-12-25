import { useId, useState } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { Dialog } from "../../../shared/ui/Dialog";
import {
  assistantPermissions,
  createAccessKey,
  type AccessKey,
  type AssistantPermission,
  type CreateAccessKeyOutcome,
  type KeyLifetime,
} from "../api/accessKeyApi";
import { CopyField } from "./CopyField";
import { PermissionFields } from "./PermissionFields";

const lifetimes: readonly KeyLifetime[] = [7, 30, 90, 365];

export function CreateKeyDialog({
  client,
  endpoint,
  onCreated,
  onClose,
}: Readonly<{
  client: LegivumApiClient;
  endpoint: string;
  onCreated: (key: AccessKey) => void;
  onClose: () => void;
}>) {
  const { t } = useTranslation();
  const id = useId();
  const [name, setName] = useState("Claude Code");
  const [permissions, setPermissions] = useState<
    ReadonlySet<AssistantPermission>
  >(() => new Set<AssistantPermission>(["books:read", "reading:read"]));
  const [lifetime, setLifetime] = useState<KeyLifetime>(90);
  const [password, setPassword] = useState("");
  const [pending, setPending] = useState(false);
  const [failure, setFailure] = useState<
    Exclude<CreateAccessKeyOutcome["kind"], "created"> | "permissions" | null
  >(null);
  // Held by this dialog alone: closing it forgets the key.
  const [secret, setSecret] = useState<string | null>(null);

  const submit = async () => {
    if (!permissions.has("books:read") && !permissions.has("reading:read")) {
      setFailure("permissions");
      return;
    }
    setPending(true);
    setFailure(null);
    const outcome = await createAccessKey(client, {
      name: name.trim(),
      permissions: assistantPermissions.filter((item) => permissions.has(item)),
      expiresInDays: lifetime,
      password,
    });
    setPending(false);
    setPassword("");
    if (outcome.kind === "created") {
      setSecret(outcome.secret);
      onCreated(outcome.key);
    } else setFailure(outcome.kind);
  };

  if (secret !== null) {
    return (
      <Dialog title={t("assistants.created.title")} onClose={onClose}>
        <div className="stack">
          <p className="notice notice--success" role="status">
            {t("assistants.created.once")}
          </p>
          <CopyField
            multiline
            label={t("assistants.created.command")}
            hint={t("assistants.created.commandHint")}
            value={claudeCodeCommand(endpoint, secret)}
          />
          <CopyField
            label={t("assistants.created.key")}
            hint={t("assistants.created.keyHint")}
            value={secret}
          />
          <div>
            <button
              type="button"
              className="btn btn--primary"
              onClick={onClose}
            >
              {t("assistants.created.done")}
            </button>
          </div>
        </div>
      </Dialog>
    );
  }

  return (
    <Dialog
      title={t("assistants.create.title")}
      onClose={onClose}
      closeDisabled={pending}
    >
      <form
        className="stack"
        onSubmit={(event) => {
          event.preventDefault();
          if (!pending) void submit();
        }}
      >
        <div className="field">
          <label className="field__label" htmlFor={`${id}-name`}>
            {t("assistants.create.name")}
          </label>
          <input
            id={`${id}-name`}
            className="input"
            type="text"
            required
            maxLength={64}
            autoComplete="off"
            aria-describedby={`${id}-name-hint`}
            value={name}
            onChange={(event) => {
              setName(event.target.value);
            }}
          />
          <p id={`${id}-name-hint`} className="field__hint">
            {t("assistants.create.nameHint")}
          </p>
        </div>
        <PermissionFields selected={permissions} onChange={setPermissions} />
        <div className="field">
          <label className="field__label" htmlFor={`${id}-lifetime`}>
            {t("assistants.create.lifetime")}
          </label>
          <select
            id={`${id}-lifetime`}
            className="input input--short"
            value={lifetime}
            onChange={(event) => {
              setLifetime(Number(event.target.value) as KeyLifetime);
            }}
          >
            {lifetimes.map((days) => (
              <option key={days} value={days}>
                {t("assistants.create.days", { count: days })}
              </option>
            ))}
          </select>
        </div>
        <div className="field">
          <label className="field__label" htmlFor={`${id}-password`}>
            {t("assistants.create.password")}
          </label>
          <input
            id={`${id}-password`}
            className="input"
            type="password"
            required
            maxLength={128}
            autoComplete="current-password"
            aria-describedby={`${id}-password-hint`}
            value={password}
            onChange={(event) => {
              setPassword(event.target.value);
            }}
          />
          <p id={`${id}-password-hint`} className="field__hint">
            {t("assistants.create.passwordHint")}
          </p>
        </div>
        {failure === null ? null : (
          <p role="alert" className="field__error">
            {t(`assistants.create.failures.${failure}`)}
          </p>
        )}
        <div>
          <button
            type="submit"
            className="btn btn--primary"
            disabled={pending || name.trim() === ""}
          >
            {pending
              ? t("assistants.create.submitting")
              : t("assistants.create.submit")}
          </button>
        </div>
      </form>
    </Dialog>
  );
}

// `user` scope: the library is the reader's, not one project folder's.
function claudeCodeCommand(endpoint: string, secret: string): string {
  return `claude mcp add --scope user --transport http legivum ${endpoint} --header "Authorization: Bearer ${secret}"`;
}
