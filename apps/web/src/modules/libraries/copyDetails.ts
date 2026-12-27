/** How a printed copy is bound, by the server's names. */
export const copyBindings = [
  "Paperback",
  "Hardcover",
  "HardcoverWithJacket",
  "Leather",
  "Spiral",
] as const;

export const copyConditions = [
  "asNew",
  "veryGood",
  "good",
  "worn",
  "damaged",
] as const;

type CopyCondition = (typeof copyConditions)[number];

// A condition is stored in the words of the language it was chosen in. Only
// the texts of the language in use are loaded, so both are named here.
const storedConditions: Readonly<Record<string, CopyCondition>> = {
  "as new": "asNew",
  "yeni gibi": "asNew",
  "very good": "veryGood",
  "çok iyi": "veryGood",
  good: "good",
  iyi: "good",
  worn: "worn",
  yıpranmış: "worn",
  damaged: "damaged",
  hasarlı: "damaged",
};

/** `null` for words a reader once typed themselves. */
export function knownCondition(value: string): CopyCondition | null {
  // In lower case, "İ" would become an "i" with a second dot.
  const words = value.trim().replaceAll("İ", "i").toLowerCase();
  return storedConditions[words] ?? null;
}

/** What the reader can say about one copy, as typed. */
export interface CopyDetailFields {
  readonly binding: string;
  readonly condition: string;
  readonly acquiredOn: string;
  readonly acquisitionSource: string;
  readonly note: string;
}

/** The same, checked; what was left empty is null. */
export type CopyDetailValues = Readonly<
  Record<keyof CopyDetailFields, string | null>
>;

export const noCopyDetails: CopyDetailFields = {
  binding: "",
  condition: "",
  acquiredOn: "",
  acquisitionSource: "",
  note: "",
};

export function copyDetailFields(
  values: Readonly<
    Partial<Record<keyof CopyDetailFields, string | null | undefined>>
  >,
): CopyDetailFields {
  return {
    binding: values.binding ?? "",
    condition: values.condition ?? "",
    acquiredOn: values.acquiredOn ?? "",
    acquisitionSource: values.acquisitionSource ?? "",
    note: values.note ?? "",
  };
}

/** Only a printed book has a binding, so it is dropped with the format. */
export function copyDetailValues(
  fields: CopyDetailFields,
  format: string,
): CopyDetailValues {
  const text = (value: string) => {
    const trimmed = value.trim();
    return trimmed === "" ? null : trimmed;
  };
  return {
    binding:
      format === "Print" && fields.binding !== "" ? fields.binding : null,
    condition: text(fields.condition),
    acquiredOn: text(fields.acquiredOn),
    acquisitionSource: text(fields.acquisitionSource),
    note: fields.note.trim() === "" ? null : fields.note,
  };
}
