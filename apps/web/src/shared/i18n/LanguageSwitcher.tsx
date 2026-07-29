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
    <label className="relative inline-flex min-h-11 items-center rounded-full border border-line bg-paper/80 px-4 shadow-sm backdrop-blur-sm focus-within:outline-2 focus-within:outline-offset-2 focus-within:outline-brand">
      <span className="sr-only">{t("language.label")}</span>
      <select
        className="cursor-pointer appearance-none bg-transparent pe-5 text-sm font-semibold text-ink outline-none"
        value={selectedLanguage}
        onChange={(event) => {
          void selectLanguage(normalizeLanguage(event.target.value));
        }}
      >
        {supportedLanguages.map((language) => (
          <option key={language} value={language}>
            {language === "en" ? t("language.english") : t("language.turkish")}
          </option>
        ))}
      </select>
      <span
        className="pointer-events-none absolute right-3 text-xs text-muted"
        aria-hidden
      >
        ↓
      </span>
    </label>
  );
}
