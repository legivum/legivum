import { useState } from "react";
import { useTranslation } from "react-i18next";
import { Navigate, useLocation, useParams } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { PageHeader } from "../../../shared/ui/PageHeader";
import { useAuth } from "../../identity-access";
import {
  mayEditBooks,
  readLibraryState,
  useLibrarySummary,
} from "../../libraries";
import type { BookList } from "../bookList";
import { ChooseFile } from "../components/ChooseFile";
import { ImportList } from "../components/ImportList";
import { PastImports } from "../components/PastImports";

export function ImportRoute() {
  const { status, apiClient } = useAuth();
  const { libraryId } = useParams();
  const { t } = useTranslation();
  if (status === "loading")
    return (
      <p role="status" className="pending-state">
        {t("import.loading")}
      </p>
    );
  if (status === "setup-required") return <Navigate to="/setup" replace />;
  if (status === "unauthenticated") return <Navigate to="/login" replace />;
  if (status === "error" || libraryId === undefined)
    return <Navigate to="/libraries" replace />;
  return (
    <ImportPage key={libraryId} client={apiClient} libraryId={libraryId} />
  );
}

function ImportPage({
  client,
  libraryId,
}: Readonly<{ client: LegivumApiClient; libraryId: string }>) {
  const { t } = useTranslation();
  const known = readLibraryState(useLocation().state);
  const library = useLibrarySummary(
    client,
    libraryId,
    known.libraryName,
    known.libraryRole,
  );
  const [list, setList] = useState<BookList | null>(null);
  return (
    <section className="page page--medium">
      <PageHeader
        crumbs={[
          { label: t("navigation.libraries"), to: "/libraries" },
          {
            label: library.name ?? t("books.title"),
            to: `/libraries/${libraryId}/books`,
            state: {
              libraryName: library.name ?? undefined,
              libraryRole: library.role ?? undefined,
            },
          },
        ]}
        title={t("import.title")}
      />
      {!mayEditBooks(library.role) ? (
        <p role="alert" className="notice notice--warn">
          {t("import.failure.forbidden")}
        </p>
      ) : list === null ? (
        <>
          <ChooseFile onRead={setList} />
          <PastImports client={client} libraryId={libraryId} />
        </>
      ) : (
        <ImportList
          client={client}
          libraryId={libraryId}
          list={list}
          onRestart={() => {
            setList(null);
          }}
        />
      )}
    </section>
  );
}
