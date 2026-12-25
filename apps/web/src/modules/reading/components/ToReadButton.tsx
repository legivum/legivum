import { useState } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { Icon } from "../../../shared/ui/Icon";
import { useToReadActions } from "../state/useToReadActions";
import { useToReadWorks } from "../state/useToReadWorks";

// The same choice as the book menu's, on the book's own page.
export function ToReadButton({
  client,
  workId,
  catalogEntryId,
  title,
}: Readonly<{
  client: LegivumApiClient;
  workId: string;
  catalogEntryId: string;
  title: string;
}>) {
  const { t } = useTranslation();
  const index = useToReadWorks(client);
  const { addBook, remove } = useToReadActions(client);
  const [pending, setPending] = useState(false);
  const listed = index.byWorkId.get(workId);

  const toggle = async () => {
    setPending(true);
    if (listed === undefined) await addBook(catalogEntryId, title);
    else await remove(listed.entryId, listed.entryRevision, title);
    setPending(false);
  };

  return (
    <div className="row">
      <button
        type="button"
        className="btn btn--secondary"
        disabled={!index.known || pending}
        onClick={() => void toggle()}
      >
        <Icon name={listed === undefined ? "list" : "minus"} />
        {listed === undefined ? t("toRead.add") : t("toRead.remove")}
      </button>
    </div>
  );
}
