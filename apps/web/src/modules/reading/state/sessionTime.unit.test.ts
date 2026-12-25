import { describe, expect, it } from "vitest";

import {
  changeTimes,
  instantAt,
  sessionInterval,
  untimedInterval,
  utcOffsetMinutes,
  wallClock,
  type SessionTimes,
} from "./sessionTime";

const istanbul = "Europe/Istanbul";
const berlin = "Europe/Berlin";
const blank: SessionTimes = {
  day: "2026-08-01",
  start: "",
  end: "",
  minutes: "",
};

function write(
  changes: readonly (readonly [keyof SessionTimes, string])[],
  timeZone = istanbul,
  from = blank,
) {
  return changes.reduce(
    (times, [field, value]) => changeTimes(times, field, value, timeZone),
    from,
  );
}

describe("session times", () => {
  it("reads and writes the clock of the session's own time zone", () => {
    const instant = instantAt("2026-08-01", "00:30", istanbul);
    expect(instant?.toISOString()).toBe("2026-07-31T21:30:00.000Z");
    expect(wallClock(instant ?? new Date(0), istanbul)).toEqual({
      day: "2026-08-01",
      time: "00:30",
    });
    expect(utcOffsetMinutes(new Date("2026-08-01T00:00:30Z"), istanbul)).toBe(
      180,
    );
    expect(instantAt("", "10:00", istanbul)).toBeNull();
  });

  it("fills the end from a duration and the duration from an end", () => {
    expect(
      write([
        ["start", "20:10"],
        ["minutes", "45"],
      ]).end,
    ).toBe("20:55");
    expect(
      write([
        ["start", "20:10"],
        ["end", "21:30"],
      ]).minutes,
    ).toBe("80");
    expect(
      write([
        ["minutes", "45"],
        ["end", "20:55"],
      ]).start,
    ).toBe("20:10");
    expect(
      write([
        ["end", "20:55"],
        ["minutes", "45"],
      ]).start,
    ).toBe("20:10");
  });

  it("keeps the duration when the start moves", () => {
    const moved = write([
      ["start", "20:10"],
      ["end", "20:55"],
      ["start", "21:00"],
    ]);
    expect(moved).toMatchObject({ end: "21:45", minutes: "45" });
  });

  it("clears what an emptied field had filled in", () => {
    const times = write([
      ["start", "20:10"],
      ["minutes", "45"],
    ]);
    expect(changeTimes(times, "minutes", "", istanbul).end).toBe("");
    expect(changeTimes(times, "end", "", istanbul).minutes).toBe("");
  });

  it("keeps a duration written without any clock time", () => {
    const times = write([["minutes", "45"]]);
    expect(times).toMatchObject({ start: "", end: "", minutes: "45" });
    expect(untimedInterval(times, istanbul)).toEqual({
      startedAt: new Date("2026-07-31T21:00:00Z"),
      endedAt: new Date("2026-07-31T21:45:00Z"),
    });
    // Emptying both times forgets them, not how long the reading took.
    const forgotten = write(
      [
        ["start", ""],
        ["end", ""],
      ],
      istanbul,
      { ...blank, start: "20:10", end: "20:55", minutes: "45" },
    );
    expect(untimedInterval(forgotten, istanbul)).not.toBeNull();
    expect(untimedInterval({ ...times, start: "20:10" }, istanbul)).toBeNull();
    expect(untimedInterval({ ...times, minutes: "" }, istanbul)).toBeNull();
  });

  it("takes an end before the start as the next day", () => {
    const times = write([
      ["start", "23:40"],
      ["end", "00:20"],
    ]);
    expect(times.minutes).toBe("40");
    expect(sessionInterval(times, istanbul)?.endedAt.toISOString()).toBe(
      "2026-08-01T21:20:00.000Z",
    );
    expect(
      sessionInterval({ ...times, end: times.start }, istanbul),
    ).toBeNull();
  });

  it("counts real time across a clock change", () => {
    const spring = { ...blank, day: "2026-03-28" };
    const times = write(
      [
        ["start", "23:30"],
        ["end", "03:30"],
      ],
      berlin,
      spring,
    );
    expect(times.minutes).toBe("180");
    // 02:30 did not exist that night.
    expect(instantAt("2026-03-29", "02:30", berlin)?.toISOString()).toBe(
      "2026-03-29T01:30:00.000Z",
    );
    // 02:30 happened twice that night.
    expect(instantAt("2026-10-25", "02:30", berlin)?.toISOString()).toBe(
      "2026-10-25T00:30:00.000Z",
    );
  });
});
