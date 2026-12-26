import type { LegivumApiClient } from "../../../shared/api/apiClient";
import type { components } from "../../../shared/api/generated/schema";

export type AccessKey = components["schemas"]["AccessKeyResponse"];
export type AccessKeyDraft = components["schemas"]["CreateAccessKeyRequest"];
export type KeyLifetime = AccessKeyDraft["expiresInDays"];

export const assistantPermissions = [
  "books:read",
  "reading:read",
  "lists:read",
  "locations:read",
  "notes:read",
  "lists:write",
] as const;
export type AssistantPermission = (typeof assistantPermissions)[number];

/** A choice that opens something: a sensitive permission alone does not. */
export function opensSomething(
  permissions: ReadonlySet<AssistantPermission>,
): boolean {
  return (["books:read", "reading:read", "lists:read"] as const).some((item) =>
    permissions.has(item),
  );
}

/** Translation keys cannot contain the colon of a permission's name. */
export function permissionTextKey(permission: string): string {
  return `assistants.permissions.${permission.replace(":", "-")}`;
}

export type AccessKeysOutcome =
  | Readonly<{ kind: "ok"; endpoint: string; keys: readonly AccessKey[] }>
  | Readonly<{ kind: "error" }>;

export async function listAccessKeys(
  client: LegivumApiClient,
): Promise<AccessKeysOutcome> {
  try {
    const { data } = await client.GET("/api/v1/account/access-keys");
    return data === undefined
      ? { kind: "error" }
      : { kind: "ok", endpoint: data.endpoint, keys: data.items };
  } catch {
    return { kind: "error" };
  }
}

export type CreateAccessKeyOutcome =
  | Readonly<{ kind: "created"; key: AccessKey; secret: string }>
  | Readonly<{ kind: "wrong-password" | "rate-limited" | "limit" | "error" }>;

export async function createAccessKey(
  client: LegivumApiClient,
  draft: AccessKeyDraft,
): Promise<CreateAccessKeyOutcome> {
  try {
    const { data, error, response } = await client.POST(
      "/api/v1/account/access-keys",
      { body: draft },
    );
    if (data !== undefined) {
      return { kind: "created", key: data.key, secret: data.secret };
    }
    if (response.status === 429) return { kind: "rate-limited" };
    if (response.status === 409) return { kind: "limit" };
    return {
      kind:
        error.code === "legivum.identity.password_confirmation_failed"
          ? "wrong-password"
          : "error",
    };
  } catch {
    return { kind: "error" };
  }
}

export async function revokeAccessKey(
  client: LegivumApiClient,
  keyId: string,
): Promise<"revoked" | "error"> {
  try {
    const { response } = await client.DELETE(
      "/api/v1/account/access-keys/{keyId}",
      { params: { path: { keyId } } },
    );
    // A key that is gone is as revoked as it can be.
    return response.ok || response.status === 404 ? "revoked" : "error";
  } catch {
    return "error";
  }
}
