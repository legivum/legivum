import { useCallback, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { useToast } from "../../../shared/ui/toastContext";
import {
  disconnectAssistant,
  listAssistantConnections,
  type AssistantConnection,
} from "../api/connectionApi";
import { AccessRow } from "./AccessRow";

type Listing =
  | Readonly<{ kind: "loading" }>
  | Readonly<{ kind: "error" }>
  | Readonly<{ kind: "ready"; items: readonly AssistantConnection[] }>;

/** The assistants that signed in, and what is missing when none can. */
export function ConnectedAssistants({
  client,
  available,
}: Readonly<{ client: LegivumApiClient; available: boolean }>) {
  const { t } = useTranslation();
  const notify = useToast();
  const [listing, setListing] = useState<Listing>({ kind: "loading" });
  const [busy, setBusy] = useState(false);
  const requestVersion = useRef(0);

  const load = useCallback(async () => {
    const version = ++requestVersion.current;
    const items = await listAssistantConnections(client);
    if (version !== requestVersion.current) return;
    setListing(items === null ? { kind: "error" } : { kind: "ready", items });
  }, [client]);

  useEffect(() => {
    // Without HTTPS the server accepts no signed-in assistant.
    if (!available) return undefined;
    queueMicrotask(() => void load());
    return () => {
      requestVersion.current += 1;
    };
  }, [available, load]);

  const disconnect = async (connection: AssistantConnection) => {
    setBusy(true);
    const outcome = await disconnectAssistant(client, connection.id);
    setBusy(false);
    if (outcome === "error") {
      notify(t("assistants.connected.endFailed"), undefined, true);
      return;
    }
    notify(t("assistants.keys.revoked", { name: connection.clientName }));
    await load();
  };

  const items = listing.kind === "ready" ? listing.items : [];
  const working = items.filter((item) => item.status === "Active");
  const ended = items.filter((item) => item.status !== "Active");
  const row = (connection: AssistantConnection) => ({
    access: { ...connection, name: connection.clientName },
    detail: connection.clientHost,
  });

  return (
    <section className="section" aria-labelledby="connected-assistants-title">
      <div className="section__head">
        <h2 id="connected-assistants-title" className="t-h2">
          {t("assistants.connected.title")}
        </h2>
      </div>
      {!available ? (
        <p className="status-text">{t("assistants.connected.unavailable")}</p>
      ) : listing.kind === "loading" ? (
        <p role="status" className="status-text">
          {t("assistants.connected.loading")}
        </p>
      ) : listing.kind === "error" ? (
        <p role="alert" className="field__error">
          {t("assistants.connected.error")}{" "}
          <button
            type="button"
            className="btn btn--ghost btn--sm"
            onClick={() => {
              setListing({ kind: "loading" });
              void load();
            }}
          >
            {t("assistants.error.retry")}
          </button>
        </p>
      ) : working.length === 0 ? (
        <p className="status-text">{t("assistants.connected.empty")}</p>
      ) : (
        <ul className="item-list">
          {working.map((connection) => (
            <li key={connection.id}>
              <AccessRow
                {...row(connection)}
                endLabel={t("assistants.connected.end")}
                confirmLabel={t("assistants.connected.confirmEnd")}
                busy={busy}
                onEnd={() => void disconnect(connection)}
              />
            </li>
          ))}
        </ul>
      )}
      {ended.length === 0 ? null : (
        <details className="disclosure mt-4">
          <summary>
            {t("assistants.connected.ended", { count: ended.length })}
          </summary>
          <ul className="item-list">
            {ended.map((connection) => (
              <li key={connection.id}>
                <AccessRow {...row(connection)} />
              </li>
            ))}
          </ul>
        </details>
      )}
    </section>
  );
}
