import type { LocalCollection } from "../localStore";

/** A copying of the books on this phone to a server; there is at most one. */
export interface StoredMove {
  readonly id: string;
  /** Marks at the server what this copying makes. */
  readonly phoneCopyId: string;
  readonly instanceOrigin: string;
  readonly accountId: string;
  readonly username: string;
  readonly startedAt: string;
  /** `stopped` only when the person said so; otherwise it goes on by itself. */
  readonly state: "copying" | "stopped" | "copied" | "taking-back";
  /** Which goal counts where the server had another one for the year. */
  readonly goals: Readonly<Record<string, "phone" | "server">>;
  /** The request whose answer has not been kept yet. */
  readonly pending: Step | null;
}

export type MovedKind = Extract<
  LocalCollection,
  | "library"
  | "location"
  | "book"
  | "cover"
  | "reading"
  | "session"
  | "rating"
  | "note"
  | "wanted"
  | "goal"
>;

type Fields = Readonly<Record<string, unknown>>;

export interface SentAttempt {
  readonly status: string;
  readonly startedOn: string | null;
  readonly finishedOn: string | null;
  readonly finishedYear: number | null;
  readonly trashed: boolean;
  /** How many entries of its progress the server has. */
  readonly progress: number;
  readonly revision: number;
  readonly refused?: boolean;
}

/** What the server has of one record, as the last answer said. */
export interface StoredSent {
  readonly id: string;
  readonly kind: MovedKind;
  readonly record: string;
  /** The server's own ID where it gives one. */
  readonly serverId?: string;
  readonly revision?: number;
  /** What was sent, to see what is different now. */
  readonly fields?: Fields;
  /** Somebody changed it at the server since. Their version stays. */
  readonly theirs?: boolean;
  /** Steps the server did not take, and why; the same is not sent again. */
  readonly refused?: Readonly<Record<string, string>>;

  readonly libraryId?: string;
  readonly entryId?: string;
  readonly workId?: string;
  readonly edition?: Fields;
  readonly editionRevision?: number;
  readonly state?: "Active" | "Archived";

  readonly design?: string | null;
  readonly front?: string | null;
  readonly spine?: string | null;

  readonly attempts?: Readonly<Record<string, SentAttempt>>;
  readonly times?: Fields;
  readonly trashed?: boolean;
  /** The goal that was there before, to put it back. */
  readonly before?: { readonly target: number } | null;
}

/** One request, complete enough to be sent again after the app was closed. */
export interface Step {
  readonly name: StepName;
  readonly kind: MovedKind;
  readonly record: string;
  readonly method: "GET" | "POST" | "PUT" | "DELETE";
  readonly path: string;
  readonly body?: Fields;
  readonly key?: string;
  /** The picture to send in the place of a body. */
  readonly picture?: string;
  /** What the phone says, where the body has its times moved back. */
  readonly fields?: Fields;
  /** The attempt of a reading it is about. */
  readonly attempt?: string;
}

export type StepName =
  | "add"
  | "look"
  | "details"
  | "copy"
  | "archive"
  | "restore"
  | "design"
  | "front"
  | "spine"
  | "attempt"
  | "progress"
  | "status"
  | "history"
  | "reopen"
  | "trash"
  | "untrash"
  | "times"
  | "change"
  | "remove";

export const sentId = (kind: MovedKind, record: string) => `${kind} ${record}`;
