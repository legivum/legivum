export const resources = {
  en: {
    translation: {
      actions: {
        returnHome: "Return home",
        skipToContent: "Skip to content",
      },
      errors: {
        notFoundCode: "404",
        notFoundTitle: "This page is not on the shelf.",
        notFoundDescription:
          "The address may have changed, or the page may not exist yet.",
        unexpectedCode: "Unexpected error",
        unexpectedTitle: "Something went wrong.",
        unexpectedDescription:
          "The application could not open this page. Return home and try again.",
      },
      home: {
        eyebrow: "Your library, in context",
        titleLead: "Keep the books.",
        titleAccent: "Remember the reading.",
        description:
          "A calm home for every edition, reading note, list, and session—wherever your books happen to be.",
        bookTitle: "A library shaped around you.",
        traits: {
          private: "Private by default",
          selfHosted: "Self-hostable",
          openSource: "Open source",
        },
      },
      language: {
        label: "Language",
        english: "English",
        turkish: "Türkçe",
      },
      navigation: {
        utility: "Utility navigation",
      },
      status: {
        loading: "Opening your library…",
      },
    },
  },
  tr: {
    translation: {
      actions: {
        returnHome: "Ana sayfaya dön",
        skipToContent: "İçeriğe geç",
      },
      errors: {
        notFoundCode: "404",
        notFoundTitle: "Bu sayfa rafta değil.",
        notFoundDescription:
          "Adres değişmiş olabilir veya bu sayfa henüz mevcut olmayabilir.",
        unexpectedCode: "Beklenmeyen hata",
        unexpectedTitle: "Bir şeyler ters gitti.",
        unexpectedDescription:
          "Uygulama bu sayfayı açamadı. Ana sayfaya dönüp tekrar deneyin.",
      },
      home: {
        eyebrow: "Kütüphanen, kendi bağlamında",
        titleLead: "Kitapları sakla.",
        titleAccent: "Okumayı hatırla.",
        description:
          "Nerede olurlarsa olsunlar her baskı, okuma notu, liste ve seans için sakin bir yuva.",
        bookTitle: "Sana göre şekillenen bir kütüphane.",
        traits: {
          private: "Varsayılan olarak gizli",
          selfHosted: "Kendi sunucunda çalışır",
          openSource: "Açık kaynak",
        },
      },
      language: {
        label: "Dil",
        english: "English",
        turkish: "Türkçe",
      },
      navigation: {
        utility: "Yardımcı gezinme",
      },
      status: {
        loading: "Kütüphanen açılıyor…",
      },
    },
  },
} as const;
