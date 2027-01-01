import { useTranslation } from "react-i18next";

import { useIsOffline } from "../../offline";
import { Hint } from "../../shared/ui/Hint";

/** All that is said about a missing connection where work can go on. */
export function OfflineSign() {
  const { t } = useTranslation();
  const isOffline = useIsOffline();
  return (
    // Always there, so that the sign is read out when it appears.
    <div aria-live="polite">
      {isOffline ? (
        <Hint icon="offline" label={t("offline.sign")} className="offline-sign">
          <strong className="block">{t("offline.sign")}</strong>
          {t("offline.explain")}
        </Hint>
      ) : null}
    </div>
  );
}
