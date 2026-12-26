import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { MenuItem } from "../../../shared/ui/Menu";
import { useToReadActions } from "../state/useToReadActions";
import type { ToReadIndex } from "../state/useToReadWorks";

// Puts a book on the reader's list, or takes it off, from the book's menu.
export function ToReadMenuItem({
  client,
  index,
  workId,
  catalogEntryId,
  title,
}: Readonly<{
  client: LegivumApiClient;
  index: ToReadIndex;
  workId: string;
  catalogEntryId: string;
  title: string;
}>) {
  const { t } = useTranslation();
  const { addBook, remove } = useToReadActions(client);
  const listed = index.byWorkId.get(workId);
  return (
    <MenuItem
      icon="list"
      disabled={!index.known}
      onSelect={() =>
        void (listed === undefined
          ? addBook(catalogEntryId, title)
          : remove(listed.entryId, listed.entryRevision, title))
      }
    >
      {listed === undefined ? t("toRead.add") : t("toRead.remove")}
    </MenuItem>
  );
}
