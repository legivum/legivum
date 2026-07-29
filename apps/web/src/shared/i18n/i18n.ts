import { createInstance, type i18n } from "i18next";
import { initReactI18next } from "react-i18next";

import {
  getBrowserStorage,
  readLanguagePreference,
  supportedLanguages,
} from "./languagePreference";
import { resources } from "./resources";

export async function createAppI18n(options?: {
  storage?: Pick<Storage, "getItem">;
}): Promise<i18n> {
  const instance = createInstance();
  const storage = options?.storage ?? getBrowserStorage();

  await instance.use(initReactI18next).init({
    resources,
    lng: readLanguagePreference(storage),
    fallbackLng: "en",
    supportedLngs: supportedLanguages,
    load: "languageOnly",
    interpolation: {
      escapeValue: false,
    },
    react: {
      useSuspense: false,
    },
  });

  return instance;
}
