import type { Schemas, LocalData } from "../localData";
import { Refused, type Ask } from "./mover";
import type { StoredSent } from "./moveRecords";

type Outcome = Schemas["LibraryTakeBackResponse"];

interface PlannedLibrary {
  readonly serverId: string;
  readonly name: string;
  readonly copied: Schemas["CopiedLibraryRecords"];
  readonly token: string;
  readonly outcome: Outcome;
}

export interface TakeBackPlan {
  readonly libraries: readonly PlannedLibrary[];
  /** List entries without a book, sessions without a reading, and goals. */
  readonly loose: readonly StoredSent[];
}

export interface TakenBack {
  readonly kept: Outcome["kept"];
  readonly keptCount: number;
  /** Libraries that stay, with the reason. */
  readonly stays: readonly {
    readonly name: string;
    readonly because: NonNullable<Outcome["libraryStaysBecause"]>;
  }[];
}

const record = (id: string, revision: number | undefined) => ({
  id,
  // The server knows no revision 0, so this one never fits.
  revision: revision ?? Number.MAX_SAFE_INTEGER,
});

/** Gone already, by a taking back whose answer was lost. */
const ifThere = async <T>(asked: Promise<T>): Promise<T | null> => {
  try {
    return await asked;
  } catch (error) {
    if (error instanceof Refused && error.status === 404) return null;
    throw error;
  }
};

function recordsOf(
  data: LocalData,
  library: StoredSent,
): Schemas["CopiedLibraryRecords"] {
  const all = data.all("sent");
  const of = (kind: StoredSent["kind"]) =>
    new Map(
      all
        .filter((sent) => sent.kind === kind)
        .map((sent) => [sent.record, sent]),
    );
  const covers = of("cover");
  const readings = all.filter(({ kind }) => kind === "reading");
  const sessions = all.filter(({ kind }) => kind === "session");
  const notes = all.filter(({ kind }) => kind === "note");
  const wanted = all.filter(({ kind }) => kind === "wanted");
  const ratings = of("rating");
  const books = all.filter(
    (sent) => sent.kind === "book" && sent.libraryId === library.serverId,
  );
  return {
    books: books.map((sent) => {
      const edition = data.get("book", sent.record)?.edition;
      const read = readings.filter(
        ({ record: id }) =>
          data.get("reading", id)?.workId === edition?.workId,
      );
      const readingIds = new Set(read.map(({ serverId }) => serverId));
      const entry = wanted.find(
        ({ workId }) => workId !== undefined && workId === sent.workId,
      );
      return {
        copyId: sent.serverId ?? "",
        copyRevision: sent.revision ?? 1,
        detailsRevision: sent.editionRevision ?? 1,
        coverRevision: covers.get(edition?.catalogEntryId ?? "")?.revision ?? 0,
        ratingRevision: ratings.get(edition?.workId ?? "")?.revision ?? null,
        toReadEntry:
          entry?.serverId === undefined
            ? null
            : record(entry.serverId, entry.revision),
        attempts: read.flatMap(({ attempts }) =>
          Object.entries(attempts ?? {}).map(([id, { revision }]) =>
            record(id, revision),
          ),
        ),
        sessions: sessions
          .filter(
            ({ fields }) =>
              typeof fields?.readingId === "string" &&
              readingIds.has(fields.readingId),
          )
          .map(({ record: id, revision }) => record(id, revision)),
        notes: notes
          .filter(({ fields }) => fields?.workId === sent.workId)
          .map(({ record: id, revision }) => record(id, revision)),
      };
    }),
    locationIds: all
      .filter(({ kind }) => kind === "location")
      .flatMap(({ record: id, serverId }) =>
        serverId !== undefined &&
        data.get("location", id)?.libraryId === library.record
          ? [serverId]
          : [],
      ),
  };
}

export const takeBack = {
  async plan(data: LocalData, ask: Ask): Promise<TakeBackPlan> {
    const libraries: PlannedLibrary[] = [];
    for (const sent of data.all("sent")) {
      if (sent.kind !== "library" || sent.serverId === undefined) continue;
      const copied = recordsOf(data, sent);
      const preview = (await ifThere(
        ask("POST", `/libraries/${sent.serverId}/take-back/preview`, copied),
      )) as Schemas["LibraryTakeBackPreviewResponse"] | null;
      if (preview !== null)
        libraries.push({
          serverId: sent.serverId,
          name: data.get("library", sent.record)?.name ?? "",
          copied,
          token: preview.confirmationToken,
          outcome: preview.outcome,
        });
    }
    const loose = data
      .all("sent")
      .filter(
        ({ kind, workId, serverId, fields, before, trashed }) =>
          (kind === "wanted" &&
            workId === undefined &&
            serverId !== undefined) ||
          (kind === "session" &&
            fields?.readingId === null &&
            trashed !== true) ||
          // Only where this copying set it.
          (kind === "goal" &&
            fields?.target !== null &&
            fields?.target !== before?.target),
      );
    return { libraries, loose };
  },

  async run(
    _data: LocalData,
    ask: Ask,
    plan: TakeBackPlan,
  ): Promise<TakenBack> {
    const outcomes: { readonly name: string; readonly outcome: Outcome }[] = [];
    for (const { serverId, name, copied, token } of plan.libraries) {
      const outcome = (await ifThere(
        ask("POST", `/libraries/${serverId}/take-back`, {
          copied,
          confirmationToken: token,
        }),
      )) as Outcome | null;
      if (outcome !== null) outcomes.push({ name, outcome });
    }
    for (const sent of plan.loose)
      try {
        await looseBack(sent, ask);
      } catch (error) {
        // Changed there since, so it stays.
        if (!(error instanceof Refused)) throw error;
      }
    return {
      kept: outcomes.flatMap(({ outcome }) => outcome.kept),
      keptCount: outcomes.reduce(
        (sum, { outcome }) => sum + Number(outcome.keptCount),
        0,
      ),
      stays: outcomes.flatMap(({ name, outcome: { libraryStaysBecause } }) =>
        libraryStaysBecause === null
          ? []
          : [{ name, because: libraryStaysBecause }],
      ),
    };
  },
};

async function looseBack(sent: StoredSent, ask: Ask): Promise<void> {
  const expectedRevision = sent.revision;
  if (sent.kind === "wanted")
    await ask("POST", `/to-read/entries/${sent.serverId ?? ""}/remove`, {
      expectedRevision,
    });
  else if (sent.kind === "session")
    await ask("POST", `/reading-sessions/${sent.record}/trash`, {
      expectedRevision,
    });
  else {
    const path = `/reading-goals/${String(sent.fields?.year)}`;
    if (sent.before == null)
      await ask("DELETE", `${path}?expectedRevision=${String(expectedRevision)}`);
    else
      await ask("PUT", path, {
        targetBooks: sent.before.target,
        expectedRevision,
      });
  }
}
