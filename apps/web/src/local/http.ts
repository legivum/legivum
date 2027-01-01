import { InvalidRequest } from "./rules";

export interface Call {
  readonly path: Readonly<Record<string, string>>;
  readonly query: URLSearchParams;
  readonly request: Request;
}

export type Handler = (call: Call) => Response | Promise<Response>;

export interface Route {
  readonly method: "GET" | "POST" | "PUT" | "DELETE";
  /** Below `/api/v1`; a part that begins with a colon is a value. */
  readonly path: string;
  /** What the server calls a request here that breaks a rule. */
  readonly invalid?: string;
  readonly answer: Handler;
}

export const json = (body: unknown, status = 200) =>
  Response.json(body, { status });
export const nothing = () => new Response(null, { status: 204 });

/** A refusal; `code` is the server's name for it, without `legivum.`. */
export const problem = (status: number, code: string) =>
  new Response(JSON.stringify({ status, code: `legivum.${code}` }), {
    status,
    headers: { "Content-Type": "application/problem+json" },
  });

export async function bodyOf<T>(call: Call): Promise<T> {
  const body: unknown = await call.request.json().catch(() => null);
  if (body === null || typeof body !== "object") throw new InvalidRequest();
  return body as T;
}

export function match(
  pattern: string,
  path: string,
): Record<string, string> | null {
  const expected = pattern.split("/");
  const actual = path.split("/");
  if (expected.length !== actual.length) return null;
  const values: Record<string, string> = {};
  for (const [index, part] of expected.entries()) {
    const value = decodeURIComponent(actual[index] ?? "");
    if (part.startsWith(":")) values[part.slice(1)] = value;
    else if (part !== value) return null;
  }
  return values;
}

export function limitOf(
  { query }: Call,
  standard: number,
  maximum: number,
  invalid: string,
): number {
  const limit = Number(query.get("limit") ?? standard);
  if (!Number.isInteger(limit) || limit < 1 || limit > maximum)
    throw new InvalidRequest(invalid);
  return limit;
}

type Key = readonly (string | number)[];

/** One page of a sorted list; the cursor is the key of its last item. */
export function pageOf<T>({
  items,
  keyOf,
  descending,
  call,
  limit,
  invalidCursor,
}: {
  readonly items: readonly T[];
  readonly keyOf: (item: T) => Key;
  readonly descending: boolean;
  readonly call: Call;
  readonly limit: number;
  readonly invalidCursor: string;
}): { readonly items: readonly T[]; readonly nextCursor: string | null } {
  const order = (a: Key, b: Key) =>
    descending ? compareKeys(b, a) : compareKeys(a, b);
  const cursor = call.query.get("cursor");
  const after = cursor === null ? null : readCursor(cursor, invalidCursor);
  const rest = items
    .map((item) => ({ item, key: keyOf(item) }))
    .filter(({ key }) => after === null || order(key, after) > 0)
    .sort((a, b) => order(a.key, b.key));
  const page = rest.slice(0, limit);
  return {
    items: page.map(({ item }) => item),
    nextCursor:
      rest.length > limit ? JSON.stringify(page.at(-1)?.key ?? []) : null,
  };
}

function readCursor(cursor: string, invalid: string): Key {
  try {
    const key: unknown = JSON.parse(cursor);
    if (Array.isArray(key)) return key as Key;
  } catch {
    // Not one of ours.
  }
  throw new InvalidRequest(invalid);
}

/** Plain order of characters, as the server's database sorts. */
export const compare = (a: string | number, b: string | number) =>
  a < b ? -1 : a > b ? 1 : 0;

function compareKeys(a: Key, b: Key): number {
  for (const [index, part] of a.entries()) {
    const order = compare(part, b[index] ?? "");
    if (order !== 0) return order;
  }
  return 0;
}
