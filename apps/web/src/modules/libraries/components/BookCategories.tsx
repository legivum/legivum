import { useCallback, useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link } from "react-router";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { getBookCategories, type BookCategory } from "../api/categoryApi";
import { CategoryDialog } from "./CategoryDialog";

// The categories of a book on its own page. Each leads to the books beside it.
export function BookCategories({
  client,
  libraryId,
  catalogEntryId,
  title,
  canEdit,
}: Readonly<{
  client: LegivumApiClient;
  libraryId: string;
  catalogEntryId: string;
  title: string;
  canEdit: boolean;
}>) {
  const { t } = useTranslation();
  const [items, setItems] = useState<readonly BookCategory[] | null>(null);
  const [editing, setEditing] = useState(false);

  const load = useCallback(async () => {
    setItems(await getBookCategories(client, libraryId, catalogEntryId));
  }, [catalogEntryId, client, libraryId]);
  useEffect(() => {
    queueMicrotask(() => void load());
  }, [load]);

  if (items === null || (items.length === 0 && !canEdit)) return null;
  return (
    <div className="row">
      {items.length === 0 ? null : (
        <ul
          aria-label={t("categories.title")}
          className="m-0 flex list-none flex-wrap gap-2 p-0"
        >
          {items.map((category) => (
            <li key={category.id}>
              <Link
                to={`/libraries/${libraryId}/books?category=${category.id}`}
                className="marker marker--brand"
              >
                {category.name}
              </Link>
            </li>
          ))}
        </ul>
      )}
      {canEdit ? (
        <button
          type="button"
          className="btn btn--ghost btn--sm"
          onClick={() => {
            setEditing(true);
          }}
        >
          {items.length === 0 ? t("categories.give") : t("categories.change")}
        </button>
      ) : null}
      {editing ? (
        <CategoryDialog
          client={client}
          libraryId={libraryId}
          books={[{ catalogEntryId, title }]}
          onClose={() => {
            setEditing(false);
          }}
          onSaved={() => {
            setEditing(false);
            void load();
          }}
        />
      ) : null}
    </div>
  );
}
