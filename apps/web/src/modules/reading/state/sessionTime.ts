// A session's day and clock times are written in the time zone it was read in,
// which need not be the zone of the device showing it.
export interface SessionTimes {
  readonly day: string;
  readonly start: string;
  readonly end: string;
  readonly minutes: string;
}

export interface SessionInterval {
  readonly startedAt: Date;
  readonly endedAt: Date;
}

const MINUTE = 60_000;
const DAY_MINUTES = 24 * 60;

export function deviceTimeZone(): string {
  return Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC";
}

export function wallClock(
  instant: Date,
  timeZone: string,
): { readonly day: string; readonly time: string } {
  const parts = Object.fromEntries(
    new Intl.DateTimeFormat("en-CA", {
      timeZone,
      calendar: "gregory",
      numberingSystem: "latn",
      hourCycle: "h23",
      year: "numeric",
      month: "2-digit",
      day: "2-digit",
      hour: "2-digit",
      minute: "2-digit",
    })
      .formatToParts(instant)
      .map((part) => [part.type, part.value]),
  );
  return {
    day: `${(parts.year ?? "").padStart(4, "0")}-${parts.month ?? ""}-${parts.day ?? ""}`,
    time: `${parts.hour ?? ""}:${parts.minute ?? ""}`,
  };
}

export function utcOffsetMinutes(instant: Date, timeZone: string): number {
  const { day, time } = wallClock(instant, timeZone);
  const minute = Math.floor(instant.getTime() / MINUTE) * MINUTE;
  return Math.round((Date.parse(`${day}T${time}:00Z`) - minute) / MINUTE);
}

// The instant a wall clock shows a time. A time skipped when clocks go forward
// becomes the one an hour later; a repeated one means its first occurrence.
export function instantAt(
  day: string,
  time: string,
  timeZone: string,
): Date | null {
  const asUtc = Date.parse(`${day}T${time}:00Z`);
  if (Number.isNaN(asUtc)) return null;
  const before = utcOffsetMinutes(
    new Date(asUtc - DAY_MINUTES * MINUTE),
    timeZone,
  );
  const after = utcOffsetMinutes(
    new Date(asUtc + DAY_MINUTES * MINUTE),
    timeZone,
  );
  const matches = [before, after]
    .map((offset) => new Date(asUtc - offset * MINUTE))
    .filter((candidate) => {
      const shown = wallClock(candidate, timeZone);
      return shown.day === day && shown.time === time;
    })
    .sort((left, right) => left.getTime() - right.getTime());
  return matches[0] ?? new Date(asUtc - before * MINUTE);
}

// An end at or before the start belongs to the next day.
export function sessionInterval(
  times: Pick<SessionTimes, "day" | "start" | "end">,
  timeZone: string,
): SessionInterval | null {
  const startedAt = instantAt(times.day, times.start, timeZone);
  if (startedAt === null || times.end === "" || times.end === times.start)
    return null;
  const endDay = times.end < times.start ? nextDay(times.day) : times.day;
  const endedAt = instantAt(endDay, times.end, timeZone);
  if (endedAt === null || endedAt <= startedAt) return null;
  return { startedAt, endedAt };
}

// Only the day and the duration are known: the interval starts with the day and
// means nothing but its length.
export function untimedInterval(
  times: SessionTimes,
  timeZone: string,
): SessionInterval | null {
  const minutes = wholeMinutes(times.minutes);
  if (times.start !== "" || times.end !== "" || minutes === null) return null;
  const startedAt = instantAt(times.day, "00:00", timeZone);
  return startedAt === null
    ? null
    : {
        startedAt,
        endedAt: new Date(startedAt.getTime() + minutes * MINUTE),
      };
}

// The end and the duration say the same thing, so writing one fills the other.
// A new start moves the end and keeps the duration.
export function changeTimes(
  current: SessionTimes,
  field: keyof SessionTimes,
  value: string,
  timeZone: string,
): SessionTimes {
  const next = { ...current, [field]: value };
  const minutes = wholeMinutes(next.minutes) ?? 0;
  const hasMinutes = minutes > 0;
  if (field === "end" || (field !== "minutes" && !hasMinutes)) {
    if (next.end === "") {
      // With no start either, the duration stands on its own.
      return field === "end" && next.start !== ""
        ? { ...next, minutes: "" }
        : next;
    }
    if (next.start === "") {
      return hasMinutes ? { ...next, start: shift(next.end, -minutes) } : next;
    }
    const interval = sessionInterval(next, timeZone);
    return interval === null
      ? { ...next, minutes: "" }
      : { ...next, minutes: String(durationMinutes(interval)) };
  }
  if (!hasMinutes) return field === "minutes" ? { ...next, end: "" } : next;
  if (next.start === "") {
    return next.end === "" || field !== "minutes"
      ? next
      : { ...next, start: shift(next.end, -minutes) };
  }
  const startedAt = instantAt(next.day, next.start, timeZone);
  if (startedAt === null) return { ...next, end: shift(next.start, minutes) };
  return {
    ...next,
    end: wallClock(new Date(startedAt.getTime() + minutes * MINUTE), timeZone)
      .time,
  };
}

function wholeMinutes(text: string): number | null {
  const minutes = /^\d+$/u.test(text) ? Number(text) : 0;
  return minutes > 0 && minutes < DAY_MINUTES ? minutes : null;
}

function durationMinutes({ startedAt, endedAt }: SessionInterval): number {
  return Math.round((endedAt.getTime() - startedAt.getTime()) / MINUTE);
}

function shift(time: string, minutes: number): string {
  return new Date(Date.parse(`2000-01-02T${time}:00Z`) + minutes * MINUTE)
    .toISOString()
    .slice(11, 16);
}

function nextDay(day: string): string {
  return new Date(Date.parse(`${day}T00:00:00Z`) + DAY_MINUTES * MINUTE)
    .toISOString()
    .slice(0, 10);
}
