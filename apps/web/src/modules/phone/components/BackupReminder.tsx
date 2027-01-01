import { useTranslation } from "react-i18next";
import { Link } from "react-router";

import { useLocalBackend } from "../../../local/localBackendContext";

/** This many books are an evening's work that nobody wants to do again. */
const MANY_BOOKS = 20;

/** Only on a phone without a server, where the books exist nowhere else. */
export function BackupReminder() {
  const { t } = useTranslation();
  const count = useLocalBackend()?.booksSinceBackup ?? 0;
  if (count < MANY_BOOKS) return null;
  return (
    <div className="notice notice--warn mb-5" role="status">
      <span>{t("phone.reminder.text", { count })}</span>
      <Link to="/backup" className="btn btn--secondary btn--sm">
        {t("phone.reminder.open")}
      </Link>
    </div>
  );
}
