import { useTranslation } from "react-i18next";

import { useAuth } from "../auth/authContext";

/** Explains why signing in waits for an earlier sign-out. */
export function PendingRevocationNote() {
  const { t } = useTranslation();
  const { pendingRevocation } = useAuth();
  return pendingRevocation === "none" ? null : (
    <p role="status" className="notice notice--warn mb-4">
      <span>{t(`auth.session.revocation.${pendingRevocation}`)}</span>
    </p>
  );
}
