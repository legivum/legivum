import { useTranslation } from "react-i18next";

import { Menu, MenuItem, MenuLabel } from "../ui/Menu";
import {
  getBrowserStorage,
  normalizeLanguage,
  supportedLanguages,
  writeLanguagePreference,
  type SupportedLanguage,
} from "./languagePreference";

const languageNames: Record<SupportedLanguage, string> = {
  en: "English",
  tr: "Türkçe",
};

function useLanguageSelection() {
  const { i18n } = useTranslation();
  const selected = normalizeLanguage(i18n.resolvedLanguage);
  const select = async (language: SupportedLanguage): Promise<void> => {
    await i18n.loadLanguages(language);
    // Without a connection the texts may not come; the page keeps its language.
    if (!i18n.hasResourceBundle(language, "translation")) return;
    writeLanguagePreference(getBrowserStorage(), language);
    await i18n.changeLanguage(language);
  };
  return { selected, select };
}

// Language choices rendered inside another menu (the account menu).
export function LanguageMenuItems() {
  const { t } = useTranslation();
  const { selected, select } = useLanguageSelection();
  return (
    <>
      <MenuLabel>{t("language.label")}</MenuLabel>
      {supportedLanguages.map((language) => (
        <MenuItem
          key={language}
          icon={language === selected ? "check" : undefined}
          onSelect={() => {
            void select(language);
          }}
        >
          <span lang={language} className={language === selected ? "" : "ps-7"}>
            {languageNames[language]}
          </span>
        </MenuItem>
      ))}
    </>
  );
}

// Stand-alone language menu for screens without an account menu.
export function LanguageSwitcher() {
  const { t } = useTranslation();
  const { selected } = useLanguageSelection();
  return (
    <Menu
      label={t("language.label")}
      icon="globe"
      text={
        <span className="t-small">
          <span className="sr-only">{t("language.label")} </span>
          {selected.toUpperCase()}
        </span>
      }
      buttonClassName="btn btn--ghost btn--sm"
    >
      <LanguageMenuItems />
    </Menu>
  );
}
