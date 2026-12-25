import type { TFunction } from "i18next";

export function durationText(t: TFunction, seconds: number): string {
  const total = Math.floor(Math.max(0, seconds) / 60);
  const hours = Math.floor(total / 60);
  const minutes = total % 60;
  if (total === 0) return t("reading.days.duration.short");
  if (hours === 0) return t("reading.days.duration.minutes", { minutes });
  if (minutes === 0) return t("reading.days.duration.hours", { hours });
  return t("reading.days.duration.both", { hours, minutes });
}
