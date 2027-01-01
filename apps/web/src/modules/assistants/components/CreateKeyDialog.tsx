import { useId, useState } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { Dialog } from "../../../shared/ui/Dialog";
import {
  createAccessKey,
  type AccessKey,
  type CreateAccessKeyOutcome,
} from "../api/accessKeyApi";
import {
  chosen,
  isBookmark,
  opensSomething,
  type PermissionArea,
} from "../permissionAreas";
import { AccessTerms } from "./AccessTerms";
import { initialTerms } from "./accessTermsValue";
import { CopyField } from "./CopyField";

export function CreateKeyDialog({
  client,
  endpoint,
  areas,
  onCreated,
  onClose,
}: Readonly<{
  client: LegivumApiClient;
  endpoint: string;
  areas: readonly PermissionArea[];
  onCreated: (key: AccessKey) => void;
  onClose: () => void;
}>) {
  const { t } = useTranslation();
  const id = useId();
  const [terms, setTerms] = useState(() => initialTerms(areas));
  const forBookmark = isBookmark(terms.permissions);
  const [typedName, setName] = useState<string | null>(null);
  const name =
    typedName ??
    (forBookmark
      ? t("assistants.permissions.presets.bookmark")
      : "Claude Code");
  const [pending, setPending] = useState(false);
  const [failure, setFailure] = useState<
    Exclude<CreateAccessKeyOutcome["kind"], "created"> | "permissions" | null
  >(null);
  // Held by this dialog alone: closing it forgets the key.
  const [secret, setSecret] = useState<string | null>(null);

  const submit = async () => {
    const { permissions } = terms;
    if (!opensSomething(permissions)) {
      setFailure("permissions");
      return;
    }
    setPending(true);
    setFailure(null);
    const outcome = await createAccessKey(client, {
      name: name.trim(),
      permissions: chosen(permissions, areas),
      expiresInDays: terms.lifetime,
      password: terms.password,
    });
    setPending(false);
    setTerms((current) => ({ ...current, password: "" }));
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
          {forBookmark ? (
            <CopyField
              label={t("assistants.created.address")}
              hint={t("assistants.created.addressHint")}
              value={new URL(endpoint).origin}
            />
          ) : (
            <CopyField
              multiline
              label={t("assistants.created.command")}
              hint={t("assistants.created.commandHint")}
              value={claudeCodeCommand(endpoint, secret)}
            />
          )}
          <CopyField
            label={t("assistants.created.key")}
            hint={t(
              forBookmark
                ? "assistants.created.deviceKeyHint"
                : "assistants.created.keyHint",
            )}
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
        <AccessTerms
          forDevices
          value={terms}
          areas={areas}
          onChange={setTerms}
        />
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
