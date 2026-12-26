import type { LegivumApiClient } from "../../../shared/api/apiClient";
import type { components } from "../../../shared/api/generated/schema";

export type AssistantConnection =
  components["schemas"]["AssistantConnectionResponse"];
export type ConnectionRequest =
  components["schemas"]["AssistantRequestResponse"];
export type ConnectionAnswer = components["schemas"]["AnswerAssistantRequest"];

export async function listAssistantConnections(
  client: LegivumApiClient,
): Promise<readonly AssistantConnection[] | null> {
  try {
    const { data } = await client.GET("/api/v1/account/assistant-connections");
    return data?.items ?? null;
  } catch {
    return null;
  }
}

export async function disconnectAssistant(
  client: LegivumApiClient,
  connectionId: string,
): Promise<"ended" | "error"> {
  try {
    const { response } = await client.DELETE(
      "/api/v1/account/assistant-connections/{connectionId}",
      { params: { path: { connectionId } } },
    );
    return response.ok || response.status === 404 ? "ended" : "error";
  } catch {
    return "error";
  }
}

export type ReviewOutcome =
  | Readonly<{ kind: "ok"; request: ConnectionRequest }>
  | Readonly<{ kind: "ended" }>
  | Readonly<{ kind: "error" }>;

export async function reviewConnectionRequest(
  client: LegivumApiClient,
  request: string,
): Promise<ReviewOutcome> {
  try {
    const { data, response } = await client.POST(
      "/api/v1/account/assistant-requests/review",
      { body: { request } },
    );
    if (data !== undefined) return { kind: "ok", request: data };
    return { kind: response.status === 410 ? "ended" : "error" };
  } catch {
    return { kind: "error" };
  }
}

export type AnswerOutcome =
  | Readonly<{ kind: "continue"; path: string }>
  | Readonly<{
      kind: "wrong-password" | "rate-limited" | "limit" | "ended" | "error";
    }>;

export async function answerConnectionRequest(
  client: LegivumApiClient,
  answer: ConnectionAnswer,
): Promise<AnswerOutcome> {
  try {
    const { data, error, response } = await client.POST(
      "/api/v1/account/assistant-requests/answer",
      { body: answer },
    );
    if (data !== undefined) {
      // The sign-in finishes on this instance; anything else is a fault.
      return data.continueAt.startsWith("/connect/authorize?")
        ? { kind: "continue", path: data.continueAt }
        : { kind: "error" };
    }
    if (response.status === 429) return { kind: "rate-limited" };
    if (response.status === 409) return { kind: "limit" };
    if (response.status === 410) return { kind: "ended" };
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
