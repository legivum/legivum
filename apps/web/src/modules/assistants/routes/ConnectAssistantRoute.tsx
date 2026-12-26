import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link, Navigate, useLocation } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { PageHeader } from "../../../shared/ui/PageHeader";
import { useAuth } from "../../identity-access";
import { assistantPermissions, opensSomething } from "../api/accessKeyApi";
import {
  answerConnectionRequest,
  reviewConnectionRequest,
  type AnswerOutcome,
  type ConnectionRequest,
} from "../api/connectionApi";
import { AccessTerms } from "../components/AccessTerms";
import {
  initialTerms,
  type AccessTermsValue,
} from "../components/accessTermsValue";

const problems = ["https", "client", "busy", "ended", "error"] as const;
type Problem = (typeof problems)[number];

/** Where an assistant's sign-in stops to ask the reader. */
export function ConnectAssistantRoute() {
  const { t } = useTranslation();
  const { status, account, apiClient, instanceOrigin } = useAuth();
  const { hash, search } = useLocation();
  if (status === "loading") {
    return (
      <p role="status" className="pending-state">
        {t("assistants.connect.loading")}
      </p>
    );
  }
  if (status === "setup-required") return <Navigate to="/setup" replace />;
  if (status !== "authenticated") return <Navigate to="/login" replace />;

  const problem = problems.find(
    (item) => item === new URLSearchParams(search).get("problem"),
  );
  const request = new URLSearchParams(hash.slice(1)).get("request");
  if (problem !== undefined || request === null) {
    return <ConnectProblem problem={problem ?? "ended"} />;
  }
  return (
    <ConnectAssistant
      key={request}
      client={apiClient}
      request={request}
      username={account?.username ?? ""}
      instance={new URL(instanceOrigin ?? window.location.origin).host}
      onContinue={(path) => {
        window.location.replace(path);
      }}
    />
  );
}

type Review =
  | Readonly<{ kind: "loading" }>
  | Readonly<{ kind: "ready"; request: ConnectionRequest }>
  | Readonly<{ kind: "problem"; problem: Problem }>;

type Failure =
  Exclude<AnswerOutcome["kind"], "continue" | "ended"> | "permissions";

export function ConnectAssistant({
  client,
  request,
  username,
  instance,
  onContinue,
}: Readonly<{
  client: LegivumApiClient;
  request: string;
  username: string;
  instance: string;
  onContinue: (path: string) => void;
}>) {
  const { t } = useTranslation();
  const [review, setReview] = useState<Review>({ kind: "loading" });
  const [terms, setTerms] = useState<AccessTermsValue>(initialTerms);
  const [pending, setPending] = useState(false);
  const [failure, setFailure] = useState<Failure | null>(null);

  useEffect(() => {
    let current = true;
    void reviewConnectionRequest(client, request).then((outcome) => {
      if (!current) return;
      setReview(
        outcome.kind === "ok"
          ? { kind: "ready", request: outcome.request }
          : { kind: "problem", problem: outcome.kind },
      );
    });
    return () => {
      current = false;
    };
  }, [client, request]);

  if (review.kind === "loading") {
    return (
      <p role="status" className="pending-state">
        {t("assistants.connect.loading")}
      </p>
    );
  }
  if (review.kind === "problem") {
    return <ConnectProblem problem={review.problem} />;
  }

  const asked = review.request;
  const offered = assistantPermissions.filter((permission) =>
    asked.requestedPermissions.includes(permission),
  );
  const allowed = offered.filter((permission) =>
    terms.permissions.has(permission),
  );

  const answer = async (allow: boolean) => {
    if (allow && !opensSomething(new Set(allowed))) {
      setFailure("permissions");
      return;
    }
    setPending(true);
    setFailure(null);
    const outcome = await answerConnectionRequest(
      client,
      allow
        ? {
            request,
            allow,
            permissions: allowed,
            expiresInDays: terms.lifetime,
            password: terms.password,
          }
        : { request, allow },
    );
    if (outcome.kind === "continue") {
      // Stays pending: the browser is leaving this page.
      onContinue(outcome.path);
      return;
    }
    setPending(false);
    setTerms((current) => ({ ...current, password: "" }));
    if (outcome.kind === "ended") {
      setReview({ kind: "problem", problem: "ended" });
    } else setFailure(outcome.kind);
  };

  return (
    <section className="page page--narrow">
      <PageHeader
        title={t("assistants.connect.title", { host: asked.clientHost })}
        meta={t("assistants.connect.subtitle", {
          name: asked.clientName,
          instance,
          username,
        })}
      />
      <form
        className="stack"
        onSubmit={(event) => {
          event.preventDefault();
          if (!pending) void answer(true);
        }}
      >
        {asked.returnsToThisDevice ? (
          <div className="notice notice--warn">
            <p>{t("assistants.connect.deviceTitle")}</p>
            <p>{t("assistants.connect.deviceWarning")}</p>
          </div>
        ) : (
          <p className="status-text">
            {t("assistants.connect.returns", { host: asked.returnHost })}
          </p>
        )}
        <AccessTerms value={terms} offered={offered} onChange={setTerms} />
        <p className="status-text">
          {t(
            allowed.includes("lists:write")
              ? "assistants.connect.changesList"
              : "assistants.connect.readOnly",
          )}
        </p>
        {failure === null ? null : (
          <p role="alert" className="field__error">
            {t(
              failure === "limit"
                ? "assistants.connect.limit"
                : failure === "error"
                  ? "assistants.connect.failed"
                  : `assistants.create.failures.${failure}`,
            )}
          </p>
        )}
        <div className="row">
          <button type="submit" className="btn btn--primary" disabled={pending}>
            {t("assistants.connect.allow")}
          </button>
          <button
            type="button"
            className="btn btn--secondary"
            disabled={pending}
            onClick={() => void answer(false)}
          >
            {t("assistants.connect.refuse")}
          </button>
        </div>
      </form>
    </section>
  );
}

function ConnectProblem({ problem }: Readonly<{ problem: Problem }>) {
  const { t } = useTranslation();
  return (
    <section className="page page--narrow">
      <div role="alert" className="error-state">
        <h1 className="t-h2">
          {t(`assistants.connect.problems.${problem}.title`)}
        </h1>
        <p>{t(`assistants.connect.problems.${problem}.description`)}</p>
        <Link className="btn btn--secondary mt-3" to="/assistants">
          {t("assistants.connect.toAssistants")}
        </Link>
      </div>
    </section>
  );
}
