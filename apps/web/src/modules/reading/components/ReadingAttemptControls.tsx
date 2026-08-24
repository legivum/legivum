import { useState } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import {
  changeReadingStatus,
  type ReadingAttempt,
  type ReadingStatus,
} from "../api/readingApi";
import { ReadingProgressForm } from "./ReadingProgressForm";

export function ReadingAttemptControls({
  client,
  attempt,
  onChanged,
}: Readonly<{
  client: LegivumApiClient;
  attempt: ReadingAttempt;
  onChanged: () => Promise<void>;
}>) {
  const { t } = useTranslation();
  const [pending, setPending] = useState(false);
  const [message, setMessage] = useState<string | null>(null);
  const isOpen = attempt.status === "Reading" || attempt.status === "Paused";

  const setStatus = async (status: ReadingStatus) => {
    setPending(true);
    setMessage(null);
    const outcome = await changeReadingStatus(
      client,
      attempt.id,
      attempt.revision,
      status,
    );
    if (outcome.kind === "ok") {
      await onChanged();
    } else if (outcome.kind !== "unauthorized") {
      if (outcome.kind === "conflict") await onChanged();
      setMessage(
        outcome.kind === "conflict"
          ? t("reading.mutation.conflict")
          : t("reading.mutation.error"),
      );
    }
    setPending(false);
  };

  if (!isOpen) return null;

  return (
    <div className="mt-5 border-t border-line pt-5">
      <ReadingProgressForm
        client={client}
        attempt={attempt}
        valueLabel={t("reading.progress.value")}
        submitLabel={t("reading.progress.save")}
        onChanged={onChanged}
        onPendingChange={setPending}
      />
      <div className="mt-4 flex flex-wrap gap-2">
        {attempt.status === "Reading" ? (
          <StatusButton
            disabled={pending}
            onClick={() => {
              void setStatus("Paused");
            }}
          >
            {t("reading.actions.pause")}
          </StatusButton>
        ) : (
          <StatusButton
            disabled={pending}
            onClick={() => {
              void setStatus("Reading");
            }}
          >
            {t("reading.actions.resume")}
          </StatusButton>
        )}
        <StatusButton
          disabled={pending}
          onClick={() => {
            void setStatus("Completed");
          }}
        >
          {t("reading.actions.complete")}
        </StatusButton>
        <StatusButton
          disabled={pending}
          onClick={() => {
            void setStatus("Abandoned");
          }}
        >
          {t("reading.actions.abandon")}
        </StatusButton>
      </div>
      {message === null ? null : (
        <p role="status" className="mt-3 text-xs leading-5 text-muted">
          {message}
        </p>
      )}
    </div>
  );
}

function StatusButton({
  children,
  disabled,
  onClick,
}: Readonly<{
  children: React.ReactNode;
  disabled: boolean;
  onClick: () => void;
}>) {
  return (
    <button
      type="button"
      disabled={disabled}
      onClick={onClick}
      className="inline-flex min-h-10 items-center rounded-full border border-line bg-paper px-4 text-xs font-bold text-ink focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand disabled:opacity-70"
    >
      {children}
    </button>
  );
}
