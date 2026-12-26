import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { Navigate, useLocation, useParams } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { Dialog } from "../../../shared/ui/Dialog";
import { PageHeader } from "../../../shared/ui/PageHeader";
import { useToast } from "../../../shared/ui/toastContext";
import { useAuth } from "../../identity-access";
import { listLibraryNames, type LibraryNameKind } from "../api/libraryApi";
import { groupAuthors } from "../authorGroups";
import { SharedNameForm } from "../components/SharedNameForm";
import type { BookName } from "../nameGroups";
import { groupPublishers } from "../publisherGroups";
import {
  readLibraryState,
  useLibrarySummary,
} from "../state/useLibrarySummary";

type ListState = "loading" | "ready" | "forbidden" | "not-found" | "error";

const grouping = { publishers: groupPublishers, authors: groupAuthors };

export function LibraryPublishersRoute() {
  return <LibraryNamesRoute kind="publishers" />;
}

export function LibraryAuthorsRoute() {
  return <LibraryNamesRoute kind="authors" />;
}

function LibraryNamesRoute({ kind }: Readonly<{ kind: LibraryNameKind }>) {
  const { status, apiClient } = useAuth();
  const { libraryId } = useParams();
  const { t } = useTranslation();

  if (status === "loading")
    return (
      <div role="status" className="pending-state">
        {t(`books.${kind}.loading`)}
      </div>
    );
  if (status === "setup-required") return <Navigate to="/setup" replace />;
  if (status === "unauthenticated") return <Navigate to="/login" replace />;
  if (status === "error" || libraryId === undefined)
    return <Navigate to="/libraries" replace />;
  return (
    <AuthenticatedLibraryNames
      key={`${kind} ${libraryId}`}
      client={apiClient}
      libraryId={libraryId}
      kind={kind}
    />
  );
}

function AuthenticatedLibraryNames({
  client,
  libraryId,
  kind,
}: Readonly<{
  client: LegivumApiClient;
  libraryId: string;
  kind: LibraryNameKind;
}>) {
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
  const [names, setNames] = useState<readonly BookName[]>([]);
  const [chosen, setChosen] = useState<ReadonlySet<string>>(new Set());
  const [naming, setNaming] = useState(false);
  const requestVersion = useRef(0);

  const load = useCallback(async () => {
    const version = ++requestVersion.current;
    const outcome = await listLibraryNames(client, libraryId, kind);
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
  }, [client, kind, libraryId]);

  useEffect(() => {
    queueMicrotask(() => void load());
    return () => {
      requestVersion.current += 1;
    };
  }, [load]);

  const groups = useMemo(() => grouping[kind](names), [kind, names]);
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
    notify(t(`books.${kind}.changed`, { count: changedBooks }));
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
        title={t(`books.${kind}.open`)}
      />

      {state === "loading" ? (
        <div role="status" className="pending-state">
          {t(`books.${kind}.loading`)}
        </div>
      ) : state !== "ready" ? (
        <div role="alert" className="error-state">
          <h2>
            {state === "forbidden"
              ? t("books.names.forbidden")
              : state === "not-found"
                ? t("books.unavailableTitle")
                : t(`books.${kind}.failed`)}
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
        <p className="status-text">{t(`books.${kind}.empty`)}</p>
      ) : (
        <>
          <p className="field__hint">{t(`books.${kind}.hint`)}</p>

          <section className="section" aria-labelledby="similar-names">
            <div className="section__head">
              <h2 id="similar-names" className="t-h2">
                {t(`books.${kind}.similar`)}
              </h2>
            </div>
            {groups.length === 0 ? (
              <p className="status-text">{t("books.names.noneSimilar")}</p>
            ) : (
              <ul className="stack m-0 list-none p-0">
                {groups.map((group) => (
                  <li
                    key={group.names.map((item) => item.name).join("\n")}
                    className="panel"
                  >
                    <SharedNameForm
                      client={client}
                      libraryId={libraryId}
                      kind={kind}
                      names={group.names}
                      suggestion={group.suggestion}
                      onChanged={changed}
                    />
                  </li>
                ))}
              </ul>
            )}
          </section>

          <section className="section" aria-labelledby="all-names">
            <div className="section__head">
              <h2 id="all-names" className="t-h2">
                {t("books.names.all")}
              </h2>
            </div>
            <p className="field__hint mb-3">{t("books.names.choose")}</p>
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
                      {t("books.names.books", { count: item.bookCount })}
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
                  {t("books.names.giveName")}
                </button>
              </div>
            )}
          </section>
        </>
      )}

      {naming && selected.length > 0 ? (
        <Dialog
          title={t("books.names.giveName")}
          onClose={() => {
            setNaming(false);
          }}
        >
          <SharedNameForm
            client={client}
            libraryId={libraryId}
            kind={kind}
            names={selected}
            suggestion={
              grouping[kind](selected)[0]?.suggestion ?? selected[0]?.name ?? ""
            }
            onChanged={changed}
          />
        </Dialog>
      ) : null}
    </section>
  );
}
