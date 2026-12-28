import { useCallback, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { Navigate } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { PageHeader } from "../../../shared/ui/PageHeader";
import { useToast } from "../../../shared/ui/toastContext";
import { useAuth } from "../../identity-access";
import {
  listAccessKeys,
  revokeAccessKey,
  type AccessKey,
} from "../api/accessKeyApi";
import { AccessRow } from "../components/AccessRow";
import { ConnectedAssistants } from "../components/ConnectedAssistants";
import { CopyField } from "../components/CopyField";
import { CreateKeyDialog } from "../components/CreateKeyDialog";
import type { PermissionArea } from "../permissionAreas";

type Listing =
  | Readonly<{ kind: "loading" }>
  | Readonly<{ kind: "error" }>
  | Readonly<{
      kind: "ready";
      endpoint: string;
      keys: readonly AccessKey[];
      areas: readonly PermissionArea[];
    }>;

export function AssistantsRoute() {
  const { t } = useTranslation();
  const { status, apiClient } = useAuth();
  if (status === "loading") {
    return (
      <p role="status" className="pending-state">
        {t("assistants.loading")}
      </p>
    );
  }
  if (status === "setup-required") return <Navigate to="/setup" replace />;
  if (status !== "authenticated") return <Navigate to="/login" replace />;
  return <Assistants client={apiClient} />;
}

function Assistants({ client }: Readonly<{ client: LegivumApiClient }>) {
  const { t } = useTranslation();
  const notify = useToast();
  const [listing, setListing] = useState<Listing>({ kind: "loading" });
  const [creating, setCreating] = useState(false);
  const [revokingId, setRevokingId] = useState<string | null>(null);
  const requestVersion = useRef(0);

  const load = useCallback(async () => {
    const version = ++requestVersion.current;
    setListing({ kind: "loading" });
    const outcome = await listAccessKeys(client);
    if (version !== requestVersion.current) return;
    setListing(
      outcome.kind === "ok"
        ? {
            kind: "ready",
            endpoint: outcome.endpoint,
            keys: outcome.keys,
            areas: outcome.areas,
          }
        : { kind: "error" },
    );
  }, [client]);

  useEffect(() => {
    queueMicrotask(() => void load());
    return () => {
      requestVersion.current += 1;
    };
  }, [load]);

  const revoke = async (key: AccessKey) => {
    setRevokingId(key.id);
    const outcome = await revokeAccessKey(client, key.id);
    setRevokingId(null);
    if (outcome === "error") {
      notify(t("assistants.keys.revokeFailed"), undefined, true);
      return;
    }
    setListing((current) =>
      current.kind === "ready"
        ? {
            ...current,
            keys: current.keys.map((item) =>
              item.id === key.id ? { ...item, status: "Revoked" } : item,
            ),
          }
        : current,
    );
    notify(t("assistants.keys.revoked", { name: key.name }));
  };

  const working =
    listing.kind === "ready"
      ? listing.keys.filter((key) => key.status === "Active")
      : [];
  const ended =
    listing.kind === "ready"
      ? listing.keys.filter((key) => key.status !== "Active")
      : [];

  return (
    <section className="page page--medium">
      <PageHeader
        title={t("assistants.title")}
        meta={t("assistants.intro")}
        actions={
          listing.kind === "ready" ? (
            <button
              type="button"
              className="btn btn--primary"
              onClick={() => {
                setCreating(true);
              }}
            >
              {t("assistants.create.open")}
            </button>
          ) : undefined
        }
      />

      {listing.kind === "loading" ? (
        <p role="status" className="pending-state">
          {t("assistants.loading")}
        </p>
      ) : listing.kind === "error" ? (
        <div role="alert" className="error-state">
          <h2>{t("assistants.error.title")}</h2>
          <p>{t("assistants.error.description")}</p>
          <button
            type="button"
            className="btn btn--primary mt-3"
            onClick={() => void load()}
          >
            {t("assistants.error.retry")}
          </button>
        </div>
      ) : (
        <>
          <section className="section" aria-labelledby="assistant-keys-title">
            <div className="section__head">
              <h2 id="assistant-keys-title" className="t-h2">
                {t("assistants.keys.title")}
              </h2>
            </div>
            {working.length === 0 ? (
              <p className="status-text">{t("assistants.keys.empty")}</p>
            ) : (
              <ul className="item-list">
                {working.map((key) => (
                  <li key={key.id}>
                    <AccessRow
                      access={key}
                      detail={<span className="font-mono">{key.hint}</span>}
                      endLabel={t("assistants.keys.revoke")}
                      confirmLabel={t("assistants.keys.confirmRevoke")}
                      busy={revokingId !== null}
                      onEnd={() => void revoke(key)}
                    />
                  </li>
                ))}
              </ul>
            )}
            {ended.length === 0 ? null : (
              <details className="disclosure mt-4">
                <summary>
                  {t("assistants.keys.ended", { count: ended.length })}
                </summary>
                <ul className="item-list">
                  {ended.map((key) => (
                    <li key={key.id}>
                      <AccessRow
                        access={key}
                        detail={<span className="font-mono">{key.hint}</span>}
                      />
                    </li>
                  ))}
                </ul>
              </details>
            )}
          </section>

          <ConnectedAssistants
            client={client}
            available={reachOf(listing.endpoint) === "https"}
          />

          <section
            className="section"
            aria-labelledby="assistant-address-title"
          >
            <div className="section__head">
              <h2 id="assistant-address-title" className="t-h2">
                {t("assistants.address.title")}
              </h2>
            </div>
            <CopyField
              label={t("assistants.address.label")}
              value={listing.endpoint}
              hint={t(`assistants.address.${reachOf(listing.endpoint)}`)}
            />
          </section>

          {creating ? (
            <CreateKeyDialog
              client={client}
              endpoint={listing.endpoint}
              areas={listing.areas}
              onCreated={(key) => {
                setListing((current) =>
                  current.kind === "ready"
                    ? { ...current, keys: [key, ...current.keys] }
                    : current,
                );
              }}
              onClose={() => {
                setCreating(false);
              }}
            />
          ) : null}
        </>
      )}
    </section>
  );
}

/** Who can reach the address, as far as the address itself tells. */
function reachOf(endpoint: string): "https" | "computer" | "network" {
  const url = new URL(endpoint);
  if (url.protocol === "https:") return "https";
  return ["localhost", "127.0.0.1", "[::1]"].includes(url.hostname)
    ? "computer"
    : "network";
}
