import { useEffect } from "react";
import { useTranslation } from "react-i18next";

import { normalizeLanguage } from "./languagePreference";

export function useDocumentLanguage(): void {
  const {
    i18n: { resolvedLanguage },
  } = useTranslation();

  useEffect(() => {
    document.documentElement.lang = normalizeLanguage(resolvedLanguage);
  }, [resolvedLanguage]);
}
