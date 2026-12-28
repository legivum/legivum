import { useEffect, useState, type ComponentType } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { useToast } from "../../../shared/ui/toastContext";
import type { ReadingNote } from "../api/readingNoteApi";

export type QuotedBook = Readonly<{ libraryId: string; copyId: string }>;
export type ShareQuoteProps = Readonly<{
  client: LegivumApiClient;
  note: ReadingNote;
  title: string;
  /** `null` when none of the reader's libraries holds the book any more. */
  book: QuotedBook | null;
  onClose: () => void;
}>;

// Few notes are shared, so the drawing code is fetched only for them.
export function ShareQuote(props: ShareQuoteProps) {
  const { t } = useTranslation();
  const notify = useToast();
  const { onClose } = props;
  const [Loaded, setLoaded] = useState<ComponentType<ShareQuoteProps> | null>(
    null,
  );
  const [failed, setFailed] = useState(false);
  useEffect(() => {
    let left = false;
    import("./ShareQuoteDialog").then(
      ({ ShareQuoteDialog }) => {
        if (!left) setLoaded(() => ShareQuoteDialog);
      },
      () => {
        if (!left) setFailed(true);
      },
    );
    return () => {
      left = true;
    };
  }, []);
  useEffect(() => {
    if (!failed) return;
    notify(t("notes.picture.openFailed"), undefined, true);
    onClose();
  }, [failed, notify, onClose, t]);
  return Loaded === null ? null : <Loaded {...props} />;
}
