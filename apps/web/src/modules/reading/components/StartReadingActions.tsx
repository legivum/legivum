import { useState } from "react";
import { useTranslation } from "react-i18next";
import { useNavigate } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { startReading } from "../api/readingApi";

export function StartReadingActions({
  client,
  targetKind,
  targetId,
  copyId,
}: Readonly<{
  client: LegivumApiClient;
  targetKind: "LibraryCatalogEntry" | "SharedEdition";
  targetId: string;
  copyId?: string;
}>) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const [pending, setPending] = useState<"Reading" | "Completed" | null>(null);
  const [message, setMessage] = useState<string | null>(null);

  const start = async (status: "Reading" | "Completed") => {
    setMessage(null);
    setPending(status);
    const outcome = await startReading(client, {
      targetKind,
      targetId,
      copyId: copyId ?? null,
      startedOn: null,
      status,
      finishedOn: null,
    });
    setPending(null);
    if (outcome.kind === "created") {
      await navigate(`/reading/${outcome.reading.id}`);
      return;
    }
    if (outcome.kind !== "unauthorized") {
      setMessage(
        outcome.kind === "conflict"
          ? t("reading.start.conflict")
          : outcome.kind === "not-found"
            ? t("reading.start.notFound")
            : outcome.kind === "invalid"
              ? t("reading.start.invalid")
              : t("reading.start.error"),
      );
    }
  };

  return (
    <div className="mt-2 min-w-0">
      <div className="flex flex-wrap gap-2">
        <button
          type="button"
          disabled={pending !== null}
          aria-busy={pending === "Reading"}
          onClick={() => void start("Reading")}
          className="inline-flex min-h-10 items-center rounded-full bg-brand px-4 text-xs font-bold text-brand-contrast focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand disabled:opacity-70"
        >
          {pending === "Reading"
            ? t("reading.start.starting")
            : t("reading.start.read")}
        </button>
        <button
          type="button"
          disabled={pending !== null}
          aria-busy={pending === "Completed"}
          onClick={() => void start("Completed")}
          className="inline-flex min-h-10 items-center rounded-full border border-line bg-paper px-4 text-xs font-bold text-ink focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand disabled:opacity-70"
        >
          {pending === "Completed"
            ? t("reading.start.saving")
            : t("reading.start.completed")}
        </button>
      </div>
      {message === null ? null : (
        <p role="status" className="mt-2 text-xs leading-5 text-muted">
          {message}
        </p>
      )}
    </div>
  );
}
