import { useTranslation } from "react-i18next";

/** Writes a rating the reader's way, such as "4,5" in Turkish. */
export function useStarsText() {
  const { t, i18n } = useTranslation();
  return (stars: number) => {
    const value = new Intl.NumberFormat(i18n.language).format(stars);
    return { value, label: t("reading.rating.value", { value }) };
  };
}
