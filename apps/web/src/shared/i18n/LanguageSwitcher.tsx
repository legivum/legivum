import { useTranslation } from "react-i18next";

import {
  getBrowserStorage,
  normalizeLanguage,
  supportedLanguages,
  writeLanguagePreference,
  type SupportedLanguage,
} from "./languagePreference";

export function LanguageSwitcher() {
  const { i18n, t } = useTranslation();
  const selectedLanguage = normalizeLanguage(i18n.resolvedLanguage);

  const selectLanguage = async (language: SupportedLanguage): Promise<void> => {
    writeLanguagePreference(getBrowserStorage(), language);
    await i18n.changeLanguage(language);
  };

  return (
    <label className="language-control">
      <span className="sr-only">{t("language.label")}</span>
      <select
        value={selectedLanguage}
        onChange={(event) => {
          void selectLanguage(normalizeLanguage(event.target.value));
        }}
      >
        {supportedLanguages.map((language) => (
          <option key={language} value={language}>
            {language.toUpperCase()}
          </option>
        ))}
      </select>
      <span
        className="pointer-events-none absolute right-0 text-xs text-muted"
        aria-hidden
      >
        ↓
      </span>
    </label>
  );
}
