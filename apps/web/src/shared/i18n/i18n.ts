import {
  createInstance,
  type BackendModule,
  type i18n,
  type ResourceKey,
} from "i18next";
import { initReactI18next } from "react-i18next";

import {
  getBrowserStorage,
  readLanguagePreference,
  supportedLanguages,
  type SupportedLanguage,
} from "./languagePreference";

const texts: Record<
  SupportedLanguage,
  () => Promise<{ default: ResourceKey }>
> = {
  en: () => import("./texts/en"),
  tr: () => import("./texts/tr"),
};

// Only the language in use is fetched; another one when the reader changes to
// it. The files hold the same texts, so none needs the other as a fallback.
const textFiles: BackendModule = {
  type: "backend",
  init: () => undefined,
  read: (language, _namespace, done) => {
    texts[language as SupportedLanguage]().then(
      (file) => {
        done(null, file.default);
      },
      (error: unknown) => {
        done(error instanceof Error ? error : new Error(String(error)), null);
      },
    );
  },
};

export async function createAppI18n(options?: {
  storage?: Pick<Storage, "getItem">;
}): Promise<i18n> {
  const instance = createInstance();
  const storage = options?.storage ?? getBrowserStorage();

  await instance
    .use(textFiles)
    .use(initReactI18next)
    .init({
      lng: readLanguagePreference(storage),
      fallbackLng: false,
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
