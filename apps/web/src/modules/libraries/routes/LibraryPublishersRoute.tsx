import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { Navigate, useLocation, useParams } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { Dialog } from "../../../shared/ui/Dialog";
import { PageHeader } from "../../../shared/ui/PageHeader";
import { useToast } from "../../../shared/ui/toastContext";
import { useAuth } from "../../identity-access";
import { listLibraryPublishers } from "../api/libraryApi";
import { PublisherNameForm } from "../components/PublisherNameForm";
import { groupPublishers, type PublisherName } from "../publisherGroups";
import {
  readLibraryState,
  useLibrarySummary,
} from "../state/useLibrarySummary";

type ListState = "loading" | "ready" | "forbidden" | "not-found" | "error";

export function LibraryPublishersRoute() {
  const { status, apiClient } = useAuth();
  const { libraryId } = useParams();
  const { t } = useTranslation();

  if (status === "loading")
    return (
      <div role="status" className="pending-state">
        {t("books.publishers.loading")}
      </div>
    );
  if (status === "setup-required") return <Navigate to="/setup" replace />;
  if (status === "unauthenticated") return <Navigate to="/login" replace />;
  if (status === "error" || libraryId === undefined)
    return <Navigate to="/libraries" replace />;
  return (
    <AuthenticatedLibraryPublishers
      key={libraryId}
      client={apiClient}
      libraryId={libraryId}
    />
  );
}

function AuthenticatedLibraryPublishers({
  client,
  libraryId,
}: Readonly<{ client: LegivumApiClient; libraryId: string }>) {
  const { t, i18n } = useTranslation();
  const notify = useToast();
  const known = readLibraryState(useLocation().state);
  const summary = useLibrarySummary(
    client,
    libraryId,
    known.libraryName,
    known.libraryRole,
  );
  const [state, setState] = useState<ListState>("loading");
  const [names, setNames] = useState<readonly PublisherName[]>([]);
  const [chosen, setChosen] = useState<ReadonlySet<string>>(new Set());
  const [naming, setNaming] = useState(false);
  const requestVersion = useRef(0);

  const load = useCallback(async () => {
    const version = ++requestVersion.current;
    const outcome = await listLibraryPublishers(client, libraryId);
    if (version !== requestVersion.current) return;
    if (outcome.kind === "ok") {
      setNames(outcome.items);
      setState("ready");
    } else {
      setState(
        outcome.kind === "forbidden" || outcome.kind === "not-found"
          ? outcome.kind
          : "error",
      );
    }
  }, [client, libraryId]);

  useEffect(() => {
    queueMicrotask(() => void load());
    return () => {
      requestVersion.current += 1;
    };
  }, [load]);

  const groups = useMemo(() => groupPublishers(names), [names]);
  const sorted = useMemo(
    () =>
      [...names].sort((left, right) =>
        left.name.localeCompare(right.name, i18n.language),
      ),
    [i18n.language, names],
  );
  const selected = names.filter((item) => chosen.has(item.name));

  function changed(changedBooks: number) {
    setNaming(false);
    setChosen(new Set());
    notify(t("books.publishers.changed", { count: changedBooks }));
    void load();
  }

  return (
    <section className="page page--medium">
      <PageHeader
        crumbs={[
          { label: t("navigation.libraries"), to: "/libraries" },
          {
            label: summary.name ?? t("books.title"),
            to: `/libraries/${libraryId}/books`,
            state: {
              libraryName: summary.name ?? undefined,
              libraryRole: summary.role ?? undefined,
            },
          },
        ]}
        title={t("books.publishers.open")}
      />

      {state === "loading" ? (
        <div role="status" className="pending-state">
          {t("books.publishers.loading")}
        </div>
      ) : state !== "ready" ? (
        <div role="alert" className="error-state">
          <h2>
            {state === "forbidden"
              ? t("books.publishers.forbidden")
              : state === "not-found"
                ? t("books.unavailableTitle")
                : t("books.publishers.failed")}
          </h2>
          {state === "error" ? (
            <button
              type="button"
              className="btn btn--secondary"
              onClick={() => {
                setState("loading");
                void load();
              }}
            >
              {t("books.retry")}
            </button>
          ) : null}
        </div>
      ) : names.length === 0 ? (
        <p className="status-text">{t("books.publishers.empty")}</p>
      ) : (
        <>
          <p className="field__hint">{t("books.publishers.hint")}</p>

          <section className="section" aria-labelledby="similar-publishers">
            <div className="section__head">
              <h2 id="similar-publishers" className="t-h2">
                {t("books.publishers.similar")}
              </h2>
            </div>
            {groups.length === 0 ? (
              <p className="status-text">{t("books.publishers.noneSimilar")}</p>
            ) : (
              <ul className="stack m-0 list-none p-0">
                {groups.map((group) => (
                  <li
                    key={group.names.map((item) => item.name).join("\n")}
                    className="panel"
                  >
                    <PublisherNameForm
                      client={client}
                      libraryId={libraryId}
                      names={group.names}
                      suggestion={group.suggestion}
                      onChanged={changed}
                    />
                  </li>
                ))}
              </ul>
            )}
          </section>

          <section className="section" aria-labelledby="all-publishers">
            <div className="section__head">
              <h2 id="all-publishers" className="t-h2">
                {t("books.publishers.all")}
              </h2>
            </div>
            <p className="field__hint mb-3">{t("books.publishers.choose")}</p>
            <ul className="item-list">
              {sorted.map((item) => (
                <li key={item.name}>
                  <label className="item-row">
                    <input
                      type="checkbox"
                      checked={chosen.has(item.name)}
                      onChange={(event) => {
                        const next = new Set(chosen);
                        if (event.target.checked) next.add(item.name);
                        else next.delete(item.name);
                        setChosen(next);
                      }}
                    />
                    <span className="min-w-0 break-words">{item.name}</span>{" "}
                    <span className="t-caption t-muted">
                      {t("books.publishers.books", { count: item.bookCount })}
                    </span>
                  </label>
                </li>
              ))}
            </ul>
            {selected.length === 0 ? null : (
              <div className="sticky bottom-20 mt-4 flex justify-end lg:bottom-4">
                <button
                  type="button"
                  className="btn btn--primary"
                  onClick={() => {
                    setNaming(true);
                  }}
                >
                  {t("books.publishers.giveName")}
                </button>
              </div>
            )}
          </section>
        </>
      )}

      {naming && selected.length > 0 ? (
        <Dialog
          title={t("books.publishers.giveName")}
          onClose={() => {
            setNaming(false);
          }}
        >
          <PublisherNameForm
            client={client}
            libraryId={libraryId}
            names={selected}
            suggestion={
              groupPublishers(selected)[0]?.suggestion ??
              selected[0]?.name ??
              ""
            }
            onChanged={changed}
          />
        </Dialog>
      ) : null}
    </section>
  );
}
