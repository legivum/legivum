import type { SupportedLanguage } from "../../shared/i18n/languagePreference";
import { lettersOf } from "./nameGroups";

// The names of the subjects that mean the same in every Legivum. They stay out
// of the general texts, because only the page of the categories needs them.
export const commonSubjects: ReadonlyMap<
  string,
  Readonly<Record<SupportedLanguage, string>>
> = new Map(
  Object.entries({
    novel: { en: "Novel", tr: "Roman" },
    "short-stories": { en: "Short stories", tr: "Öykü" },
    poetry: { en: "Poetry", tr: "Şiir" },
    plays: { en: "Plays", tr: "Tiyatro oyunu" },
    "crime-fiction": { en: "Crime and thrillers", tr: "Polisiye ve gerilim" },
    "science-fiction": { en: "Science fiction", tr: "Bilimkurgu" },
    fantasy: { en: "Fantasy", tr: "Fantastik" },
    "historical-fiction": { en: "Historical fiction", tr: "Tarihî roman" },
    comics: { en: "Comics and graphic novels", tr: "Çizgi roman" },
    children: { en: "Children's books", tr: "Çocuk kitapları" },
    "young-adult": { en: "Young adult", tr: "Gençlik" },
    essays: { en: "Essays", tr: "Deneme" },
    memoirs: {
      en: "Memoirs, letters and diaries",
      tr: "Anı, mektup ve günlük",
    },
    biography: { en: "Biography", tr: "Biyografi" },
    philosophy: { en: "Philosophy", tr: "Felsefe" },
    religion: { en: "Religion", tr: "Din" },
    mythology: { en: "Mythology", tr: "Mitoloji" },
    psychology: { en: "Psychology", tr: "Psikoloji" },
    society: { en: "Society", tr: "Toplum" },
    politics: { en: "Politics", tr: "Siyaset" },
    law: { en: "Law", tr: "Hukuk" },
    economics: { en: "Economics", tr: "Ekonomi" },
    business: { en: "Business", tr: "İş dünyası" },
    history: { en: "History", tr: "Tarih" },
    archaeology: { en: "Archaeology", tr: "Arkeoloji" },
    travel: { en: "Travel", tr: "Gezi" },
    language: { en: "Language", tr: "Dil" },
    "literary-studies": { en: "Literary studies", tr: "Edebiyat incelemesi" },
    art: { en: "Art", tr: "Sanat" },
    architecture: { en: "Architecture", tr: "Mimarlık" },
    music: { en: "Music", tr: "Müzik" },
    "film-and-theatre": { en: "Film and theatre", tr: "Sinema ve tiyatro" },
    photography: { en: "Photography", tr: "Fotoğraf" },
    sport: { en: "Sport", tr: "Spor" },
    health: { en: "Health", tr: "Sağlık" },
    food: { en: "Food and drink", tr: "Yemek" },
    hobbies: { en: "Hobbies and crafts", tr: "Hobi ve el işi" },
    nature: { en: "Nature", tr: "Doğa" },
    science: { en: "Science", tr: "Bilim" },
    mathematics: { en: "Mathematics", tr: "Matematik" },
    computing: { en: "Computing", tr: "Bilgisayar" },
    engineering: { en: "Engineering", tr: "Mühendislik" },
    education: { en: "Education and textbooks", tr: "Eğitim ve ders kitabı" },
    reference: { en: "Reference and dictionaries", tr: "Başvuru ve sözlük" },
  }),
);

/** Its name, or null for one that only a newer app knows. */
export function subjectLabel(
  code: string,
  language: SupportedLanguage,
): string | null {
  return commonSubjects.get(code)?.[language] ?? null;
}

/** The subject whose name in any language is the category's own name. */
export function subjectNamed(name: string): string | null {
  const wanted = lettersOf(name.trim());
  for (const [code, byLanguage] of commonSubjects)
    if (Object.values(byLanguage).some((label) => lettersOf(label) === wanted))
      return code;
  return null;
}
