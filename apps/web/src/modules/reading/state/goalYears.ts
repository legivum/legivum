/** The years whose goals are shown, by the reader's own calendar. */
export function goalYears(today: Date): readonly number[] {
  const year = today.getFullYear();
  return today.getMonth() === 11 ? [year, year + 1] : [year];
}
