import { useTranslation } from "react-i18next";

import { useAuth } from "../auth/authContext";

/**
 * Says that this address is not encrypted, and what that means. It only
 * informs: everything stays usable. The app has its own question about this.
 */
export function UnencryptedNote() {
  const { t } = useTranslation();
  const { mode } = useAuth();
  return mode === "native" || window.isSecureContext ? null : (
    <p className="notice notice--warn mb-4">
      <span>{t("auth.unencrypted")}</span>
    </p>
  );
}
