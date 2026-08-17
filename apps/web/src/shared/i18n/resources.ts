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
          open: "Open {{name}}",
        },
        roles: {
          owner: "Owner",
        },
      },
      books: {
        eyebrow: "Selected library",
        title: "Books",
        description:
          "Browse this library or add a book from the edition in your hands.",
        backToLibraries: "Back to libraries",
        loading: "Loading books…",
        loadingMore: "Loading…",
        loadMore: "Load more",
        emptyTitle: "No books here yet",
        emptyDescription:
          "Add the first book with the short form beside this list.",
        errorTitle: "Books could not be loaded.",
        errorDescription:
          "Check your connection and try loading the list again.",
        retry: "Try again",
        unavailableTitle: "This library is unavailable.",
        unavailableDescription:
          "It may no longer exist, or your access may have changed.",
        unknownAuthor: "Author not recorded",
        translatedBy: "Translated by {{names}}",
        formats: {
          print: "Print",
          ebook: "E-book",
          audiobook: "Audiobook",
        },
        media: {
          physical: "Physical",
          digital: "Digital",
        },
        card: {
          sharedBadge: "Shared catalog",
          promote: "Share with catalog",
          promoting: "Sharing…",
          promoteSuccess: "This edition is now in the shared catalog.",
          promoteRefreshError:
            "This edition was shared, but the list could not be refreshed.",
          promoteForbidden:
            "Only an instance administrator can share an edition.",
          promoteNotFound: "This edition is no longer available.",
          promoteError: "The edition could not be shared. Try again.",
        },
        shared: {
          description:
            "Search editions other libraries already shared, then add your own copy.",
          queryLabel: "Search the shared catalog",
          queryHint: "Search by title or ISBN using at least 2 characters.",
          queryValidation:
            "Enter between 2 and 100 characters without line breaks.",
          search: "Search",
          searching: "Searching…",
          idle: "Search the shared catalog to see editions here.",
          loading: "Searching the shared catalog…",
          searchError: "The shared catalog could not be searched. Try again.",
          empty: "No shared edition matches this search.",
          resultsLegend: "Shared editions",
          mediumLabel: "Medium",
          add: "Add copy",
          adding: "Adding…",
          success: "Copy added from the shared catalog.",
          refreshError: "Copy added, but the list could not be refreshed.",
          validation: "Check the copy details and try again.",
          conflict: "This retry conflicted with an earlier attempt. Try again.",
          forbidden: "Your library role cannot add books.",
          notFound: "This library is no longer available.",
          editionMissing:
            "This edition is no longer in the shared catalog. Search again.",
          addError: "The copy could not be added. Try again.",
        },
        add: {
          title: "Add a book",
          modeLegend: "How do you want to add this book?",
          modeManual: "Create manually",
          modeShared: "Use shared catalog",
          description:
            "Start with the essentials. More edition details can be added later.",
          titleLabel: "Title",
          authorsLabel: "Authors (optional)",
          translatorsLabel: "Translators (optional)",
          isbnLabel: "ISBN (optional)",
          yearLabel: "Publication year (optional)",
          pagesLabel: "Page count (optional)",
          formatLabel: "Format",
          mediumLabel: "Medium",
          moreDetails: "More edition details",
          moreDetailsDescription:
            "Add language, original-title, publishing, edition, and audiobook details when known.",
          titleLanguageLabel: "Title language (optional)",
          originalTitleLabel: "Original title (optional)",
          originalTitleLanguageLabel: "Original title language (optional)",
          subtitleLabel: "Subtitle (optional)",
          editionLanguageLabel: "Edition language (optional)",
          publisherLabel: "Publisher (optional)",
          editionNumberLabel: "Edition number (optional)",
          editionStatementLabel: "Edition statement (optional)",
          durationLabel: "Duration in seconds (optional)",
          submit: "Add book",
          submitting: "Adding…",
          titleValidation:
            "Enter a title between 1 and 500 characters without line breaks.",
          detailsValidation:
            "Use valid whole numbers and no more than 16 comma-separated names per contributor field.",
          validation: "Check the book details and try again.",
          conflict: "This retry conflicted with an earlier attempt. Try again.",
          forbidden: "Your library role cannot add books.",
          notFound: "This library is no longer available.",
          error: "The book could not be added. Try again.",
          success: "Book added.",
          refreshError: "Book added, but the list could not be refreshed.",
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
          open: "{{name}} kütüphanesini aç",
        },
        roles: {
          owner: "Sahip",
        },
      },
      books: {
        eyebrow: "Seçili kütüphane",
        title: "Kitaplar",
        description: "Bu kütüphaneye göz at veya elindeki baskıyı ekle.",
        backToLibraries: "Kütüphanelere dön",
        loading: "Kitaplar yükleniyor…",
        loadingMore: "Yükleniyor…",
        loadMore: "Daha fazla yükle",
        emptyTitle: "Burada henüz kitap yok",
        emptyDescription: "Yandaki kısa formla ilk kitabı ekle.",
        errorTitle: "Kitaplar yüklenemedi.",
        errorDescription:
          "Bağlantını kontrol edip listeyi yeniden yüklemeyi dene.",
        retry: "Tekrar dene",
        unavailableTitle: "Bu kütüphaneye ulaşılamıyor.",
        unavailableDescription:
          "Kütüphane silinmiş veya erişimin değişmiş olabilir.",
        unknownAuthor: "Yazar kaydedilmemiş",
        translatedBy: "Çeviren: {{names}}",
        formats: {
          print: "Basılı",
          ebook: "E-kitap",
          audiobook: "Sesli kitap",
        },
        media: {
          physical: "Fiziksel",
          digital: "Dijital",
        },
        card: {
          sharedBadge: "Ortak katalog",
          promote: "Katalogla paylaş",
          promoting: "Paylaşılıyor…",
          promoteSuccess: "Bu baskı artık ortak katalogda.",
          promoteRefreshError: "Baskı paylaşıldı ancak liste yenilenemedi.",
          promoteForbidden:
            "Bir baskıyı yalnızca örnek yöneticisi paylaşabilir.",
          promoteNotFound: "Bu baskı artık mevcut değil.",
          promoteError: "Baskı paylaşılamadı. Tekrar dene.",
        },
        shared: {
          description:
            "Diğer kütüphanelerin paylaştığı baskıları ara, sonra kendi kopyanı ekle.",
          queryLabel: "Ortak katalogda ara",
          queryHint: "En az 2 karakterle başlığa veya ISBN'e göre ara.",
          queryValidation:
            "Satır sonu kullanmadan 2 ile 100 karakter arasında bir arama gir.",
          search: "Ara",
          searching: "Aranıyor…",
          idle: "Baskıları burada görmek için ortak katalogda ara.",
          loading: "Ortak katalog aranıyor…",
          searchError: "Ortak katalogda arama yapılamadı. Tekrar dene.",
          empty: "Bu aramayla eşleşen ortak baskı yok.",
          resultsLegend: "Ortak baskılar",
          mediumLabel: "Ortam",
          add: "Kopya ekle",
          adding: "Ekleniyor…",
          success: "Ortak katalogdan kopya eklendi.",
          refreshError: "Kopya eklendi ancak liste yenilenemedi.",
          validation: "Kopya bilgilerini kontrol edip tekrar dene.",
          conflict: "Bu tekrar önceki bir denemeyle çakıştı. Yeniden dene.",
          forbidden: "Kütüphane rolün kitap eklemeye izin vermiyor.",
          notFound: "Bu kütüphane artık mevcut değil.",
          editionMissing:
            "Bu baskı artık ortak katalogda değil. Yeniden arama yap.",
          addError: "Kopya eklenemedi. Tekrar dene.",
        },
        add: {
          title: "Kitap ekle",
          modeLegend: "Bu kitabı nasıl eklemek istersin?",
          modeManual: "Elle oluştur",
          modeShared: "Ortak kataloğu kullan",
          description:
            "Temel bilgilerle başla. Diğer baskı ayrıntıları sonra eklenebilir.",
          titleLabel: "Başlık",
          authorsLabel: "Yazarlar (isteğe bağlı)",
          translatorsLabel: "Çevirmenler (isteğe bağlı)",
          isbnLabel: "ISBN (isteğe bağlı)",
          yearLabel: "Basım yılı (isteğe bağlı)",
          pagesLabel: "Sayfa sayısı (isteğe bağlı)",
          formatLabel: "Biçim",
          mediumLabel: "Ortam",
          moreDetails: "Diğer baskı ayrıntıları",
          moreDetailsDescription:
            "Biliniyorsa dil, özgün başlık, yayınevi, baskı ve sesli kitap ayrıntılarını ekle.",
          titleLanguageLabel: "Başlık dili (isteğe bağlı)",
          originalTitleLabel: "Özgün başlık (isteğe bağlı)",
          originalTitleLanguageLabel: "Özgün başlığın dili (isteğe bağlı)",
          subtitleLabel: "Alt başlık (isteğe bağlı)",
          editionLanguageLabel: "Baskı dili (isteğe bağlı)",
          publisherLabel: "Yayınevi (isteğe bağlı)",
          editionNumberLabel: "Baskı numarası (isteğe bağlı)",
          editionStatementLabel: "Baskı açıklaması (isteğe bağlı)",
          durationLabel: "Saniye olarak süre (isteğe bağlı)",
          submit: "Kitap ekle",
          submitting: "Ekleniyor…",
          titleValidation:
            "Satır sonu kullanmadan 1 ile 500 karakter arasında bir başlık gir.",
          detailsValidation:
            "Geçerli tam sayılar ve her katkı alanında en fazla 16 virgülle ayrılmış ad kullan.",
          validation: "Kitap bilgilerini kontrol edip tekrar dene.",
          conflict: "Bu tekrar önceki bir denemeyle çakıştı. Yeniden dene.",
          forbidden: "Kütüphane rolün kitap eklemeye izin vermiyor.",
          notFound: "Bu kütüphane artık mevcut değil.",
          error: "Kitap eklenemedi. Tekrar dene.",
          success: "Kitap eklendi.",
          refreshError: "Kitap eklendi ancak liste yenilenemedi.",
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
