import type { LegivumApiClient } from "../../../shared/api/apiClient";
import type { components } from "../../../shared/api/generated/schema";

export type LibraryListItem = components["schemas"]["LibraryListItemResponse"];

export type ListLibrariesOutcome =
  | {
      readonly kind: "ok";
      readonly items: readonly LibraryListItem[];
      readonly nextCursor: string | null;
    }
  | { readonly kind: "unauthorized" }
  | { readonly kind: "invalid" }
  | { readonly kind: "error" };

export async function listLibraries(
  client: LegivumApiClient,
  cursor?: string,
): Promise<ListLibrariesOutcome> {
  try {
    const { data, response } = await client.GET("/api/v1/libraries", {
      params: {
        query: {
          limit: 20,
          ...(cursor === undefined ? {} : { cursor }),
        },
      },
    });
    if (data !== undefined) {
      return {
        kind: "ok",
        items: data.items,
        nextCursor: data.nextCursor,
      };
    }
    if (response.status === 401) {
      return { kind: "unauthorized" };
    }
    if (response.status === 400) {
      return { kind: "invalid" };
    }
    return { kind: "error" };
  } catch {
    return { kind: "error" };
  }
}

export type CreateLibraryOutcome =
  | { readonly kind: "created" }
  | { readonly kind: "invalid" }
  | { readonly kind: "conflict" }
  | { readonly kind: "unauthorized" }
  | { readonly kind: "error" };

export async function createLibrary(
  client: LegivumApiClient,
  idempotencyKey: string,
  name: string,
  description: string | null,
): Promise<CreateLibraryOutcome> {
  try {
    const { data, response } = await client.POST("/api/v1/libraries", {
      body: { name, description },
      params: {
        header: {
          "Idempotency-Key": idempotencyKey,
          // The authenticated fetch guard replaces this type-level placeholder
          // with the private in-memory token immediately before transmission.
          "X-CSRF-Token": "managed-by-auth-provider",
        },
      },
    });
    if (data !== undefined) {
      return { kind: "created" };
    }
    if (response.status === 400) {
      return { kind: "invalid" };
    }
    if (response.status === 401) {
      return { kind: "unauthorized" };
    }
    if (response.status === 409) {
      return { kind: "conflict" };
    }
    return { kind: "error" };
  } catch {
    return { kind: "error" };
  }
}
