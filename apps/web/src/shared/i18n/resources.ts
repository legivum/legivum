export const resources = {
  en: {
    translation: {
      actions: {
        returnHome: "Return home",
        skipToContent: "Skip to content",
      },
      auth: {
        loading: "Checking your session…",
        error: {
          title: "Something went wrong.",
          description:
            "We couldn't reach the server. Check your connection and try again.",
          retry: "Try again",
        },
        setup: {
          title: "Create the first administrator",
          subtitle: "Choose the credentials for this Legivum instance.",
          usernameLabel: "Username",
          passwordLabel: "Password",
          passwordHint: "Use at least 12 characters.",
          submit: "Create administrator",
          submitting: "Creating…",
          invalid:
            "Setup could not be completed. The link may have expired, or the details were invalid. Generate a new setup link and try again.",
          genericError: "Something went wrong. Please try again.",
          missing: {
            title: "This setup link is not valid.",
            description:
              "Open the one-time link produced by the setup command.",
            hint: "Setup links expire 15 minutes after they are created.",
          },
        },
        login: {
          title: "Sign in",
          subtitle: "Enter your administrator credentials.",
          usernameLabel: "Username",
          passwordLabel: "Password",
          submit: "Sign in",
          submitting: "Signing in…",
          invalid: "The username or password is incorrect.",
          rateLimited: "Too many attempts. Wait a minute and try again.",
          genericError: "Something went wrong. Please try again.",
        },
        shell: {
          greeting: "Signed in as {{username}}",
          adminBadge: "Instance administrator",
          signOut: "Sign out",
          signingOut: "Signing out…",
          signOutError: "We couldn't sign you out. Please try again.",
        },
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
        openLibraries: "Open libraries",
        bookTitle: "A library shaped around you.",
        traits: {
          private: "Private by default",
          selfHosted: "Self-hostable",
          openSource: "Open source",
        },
      },
      libraries: {
        eyebrow: "Your spaces",
        title: "Libraries",
        description:
          "Create a separate library for each home, collection, or shared shelf.",
        backHome: "Back home",
        create: {
          title: "Create a library",
          description: "Start with a name. You can add books in the next step.",
          nameLabel: "Library name",
          descriptionLabel: "Description (optional)",
          submit: "Create library",
          submitting: "Creating…",
          nameValidation:
            "Enter a name between 1 and 120 characters without line breaks.",
          descriptionValidation:
            "Use no more than 2,000 characters for the description.",
          conflict:
            "This request conflicted with an earlier attempt. Try again.",
          error: "The library could not be created. Try again.",
          success: "Library created.",
          refreshError:
            "Library created, but the list could not be refreshed. Try loading it again.",
        },
        list: {
          loading: "Loading libraries…",
          loadingMore: "Loading…",
          loadMore: "Load more",
          emptyTitle: "No libraries yet",
          emptyDescription:
            "Create your first library to start organizing your books.",
          errorTitle: "Libraries could not be loaded.",
          errorDescription:
            "Check your connection and try loading the list again.",
          retry: "Try again",
          noDescription: "No description",
        },
        roles: {
          owner: "Owner",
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
      auth: {
        loading: "Oturumun denetleniyor…",
        error: {
          title: "Bir şeyler ters gitti.",
          description:
            "Sunucuya ulaşılamadı. Bağlantını kontrol edip tekrar dene.",
          retry: "Tekrar dene",
        },
        setup: {
          title: "İlk yöneticiyi oluştur",
          subtitle: "Bu Legivum örneği için kimlik bilgilerini belirle.",
          usernameLabel: "Kullanıcı adı",
          passwordLabel: "Parola",
          passwordHint: "En az 12 karakter kullan.",
          submit: "Yöneticiyi oluştur",
          submitting: "Oluşturuluyor…",
          invalid:
            "Kurulum tamamlanamadı. Bağlantının süresi dolmuş ya da bilgiler geçersiz olabilir. Yeni bir kurulum bağlantısı üretip tekrar dene.",
          genericError: "Bir şeyler ters gitti. Lütfen tekrar dene.",
          missing: {
            title: "Bu kurulum bağlantısı geçerli değil.",
            description:
              "Kurulum komutunun ürettiği tek kullanımlık bağlantıyı aç.",
            hint: "Kurulum bağlantıları oluşturulduktan 15 dakika sonra sona erer.",
          },
        },
        login: {
          title: "Giriş yap",
          subtitle: "Yönetici kimlik bilgilerini gir.",
          usernameLabel: "Kullanıcı adı",
          passwordLabel: "Parola",
          submit: "Giriş yap",
          submitting: "Giriş yapılıyor…",
          invalid: "Kullanıcı adı veya parola hatalı.",
          rateLimited: "Çok fazla deneme. Bir dakika bekleyip tekrar dene.",
          genericError: "Bir şeyler ters gitti. Lütfen tekrar dene.",
        },
        shell: {
          greeting: "{{username}} olarak giriş yaptın",
          adminBadge: "Örnek yöneticisi",
          signOut: "Çıkış yap",
          signingOut: "Çıkış yapılıyor…",
          signOutError: "Çıkış yapılamadı. Lütfen tekrar dene.",
        },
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
        openLibraries: "Kütüphaneleri aç",
        bookTitle: "Sana göre şekillenen bir kütüphane.",
        traits: {
          private: "Varsayılan olarak gizli",
          selfHosted: "Kendi sunucunda çalışır",
          openSource: "Açık kaynak",
        },
      },
      libraries: {
        eyebrow: "Alanların",
        title: "Kütüphaneler",
        description:
          "Her ev, koleksiyon veya ortak raf için ayrı bir kütüphane oluştur.",
        backHome: "Ana sayfaya dön",
        create: {
          title: "Kütüphane oluştur",
          description:
            "Bir adla başla. Kitapları sonraki adımda ekleyebilirsin.",
          nameLabel: "Kütüphane adı",
          descriptionLabel: "Açıklama (isteğe bağlı)",
          submit: "Kütüphane oluştur",
          submitting: "Oluşturuluyor…",
          nameValidation:
            "Satır sonu kullanmadan 1 ile 120 karakter arasında bir ad gir.",
          descriptionValidation:
            "Açıklama için en fazla 2.000 karakter kullan.",
          conflict: "Bu istek önceki bir denemeyle çakıştı. Tekrar dene.",
          error: "Kütüphane oluşturulamadı. Tekrar dene.",
          success: "Kütüphane oluşturuldu.",
          refreshError:
            "Kütüphane oluşturuldu ancak liste yenilenemedi. Tekrar yüklemeyi dene.",
        },
        list: {
          loading: "Kütüphaneler yükleniyor…",
          loadingMore: "Yükleniyor…",
          loadMore: "Daha fazla yükle",
          emptyTitle: "Henüz kütüphane yok",
          emptyDescription:
            "Kitaplarını düzenlemeye başlamak için ilk kütüphaneni oluştur.",
          errorTitle: "Kütüphaneler yüklenemedi.",
          errorDescription:
            "Bağlantını kontrol edip listeyi yeniden yüklemeyi dene.",
          retry: "Tekrar dene",
          noDescription: "Açıklama yok",
        },
        roles: {
          owner: "Sahip",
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
