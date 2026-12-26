import { useCallback, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { Navigate } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { PageHeader } from "../../../shared/ui/PageHeader";
import { useToast } from "../../../shared/ui/toastContext";
import { useAuth } from "../../identity-access";
import {
  listAccessKeys,
  permissionTextKey,
  revokeAccessKey,
  type AccessKey,
} from "../api/accessKeyApi";
import { CopyField } from "../components/CopyField";
import { CreateKeyDialog } from "../components/CreateKeyDialog";

type Listing =
  | Readonly<{ kind: "loading" }>
  | Readonly<{ kind: "error" }>
  | Readonly<{ kind: "ready"; endpoint: string; keys: readonly AccessKey[] }>;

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
        ? { kind: "ready", endpoint: outcome.endpoint, keys: outcome.keys }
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
                    <KeyRow
                      accessKey={key}
                      busy={revokingId !== null}
                      onRevoke={() => void revoke(key)}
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
                      <KeyRow accessKey={key} />
                    </li>
                  ))}
                </ul>
              </details>
            )}
          </section>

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

function KeyRow({
  accessKey,
  busy = false,
  onRevoke,
}: Readonly<{
  accessKey: AccessKey;
  busy?: boolean;
  onRevoke?: () => void;
}>) {
  const { t, i18n } = useTranslation();
  const [confirming, setConfirming] = useState(false);
  const date = (value: string) =>
    new Intl.DateTimeFormat(i18n.language, { dateStyle: "medium" }).format(
      new Date(value),
    );
  const dateTime = (value: string) =>
    new Intl.DateTimeFormat(i18n.language, {
      dateStyle: "medium",
      timeStyle: "short",
    }).format(new Date(value));
  return (
    <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2 py-3.5">
      <div className="min-w-0 flex-1 basis-60">
        <p className="m-0 font-semibold [overflow-wrap:anywhere]">
          {accessKey.name}
        </p>
        <p className="item-row__meta">
          {accessKey.permissions
            .map((permission) =>
              t(`${permissionTextKey(permission)}.name`, {
                defaultValue: permission,
              }),
            )
            .join(" · ")}
        </p>
        <p className="item-row__meta">
          {accessKey.lastUsedAt === null
            ? t("assistants.keys.neverUsed")
            : t("assistants.keys.lastUsed", {
                date: dateTime(accessKey.lastUsedAt),
              })}{" "}
          ·{" "}
          {t(`assistants.keys.ends.${accessKey.status}`, {
            date: date(accessKey.expiresAt),
          })}{" "}
          · <span className="font-mono">{accessKey.hint}</span>
        </p>
      </div>
      {onRevoke === undefined ? null : confirming ? (
        <div
          className="row"
          role="group"
          aria-label={t("assistants.keys.confirm", { name: accessKey.name })}
        >
          <button
            type="button"
            className="btn btn--danger btn--sm"
            disabled={busy}
            autoFocus
            onClick={onRevoke}
          >
            {t("assistants.keys.confirmRevoke")}
          </button>
          <button
            type="button"
            className="btn btn--ghost btn--sm"
            onClick={() => {
              setConfirming(false);
            }}
          >
            {t("assistants.keys.keep")}
          </button>
        </div>
      ) : (
        <button
          type="button"
          className="btn btn--secondary btn--sm"
          disabled={busy}
          aria-label={t("assistants.keys.revokeNamed", {
            name: accessKey.name,
          })}
          onClick={() => {
            setConfirming(true);
          }}
        >
          {t("assistants.keys.revoke")}
        </button>
      )}
    </div>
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
