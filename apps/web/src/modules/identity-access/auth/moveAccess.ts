import type { Connection, MoveAccess } from "../../../local/move/moveContext";
import { NativeAuth } from "../native/nativeAuthBridge";
import { createNativeAuthenticatedApiFetch } from "./nativeAuthenticatedApiClient";
import { checkNativeSession } from "./nativeSessionCheck";

/**
 * The phone stays the place of the books while this signs in to a server: the
 * app itself changes over only when everything has arrived.
 */
export const moveAccess: MoveAccess = { connect, signIn, leave };

async function connect(): Promise<Connection> {
  const { instanceOrigin, hasRefreshToken } =
    await NativeAuth.getConfiguration();
  if (instanceOrigin === undefined || !hasRefreshToken) return "signed-out";
  const check = await checkNativeSession({
    credentials: NativeAuth,
    origin: instanceOrigin,
  });
  if (check.kind === "unauthenticated") return "signed-out";
  if (check.kind !== "verified") return "unreachable";
  return {
    origin: instanceOrigin,
    accountId: check.account.accountId,
    username: check.account.username,
    fetch: createNativeAuthenticatedApiFetch({
      baseUrl: instanceOrigin,
      getAccessToken: () => NativeAuth.getAccessToken(),
      getSessionGeneration: () => 0,
      onUnauthorized: () => undefined,
    }),
  };
}

async function signIn(
  address?: Readonly<{ url: string; allowInsecureHttp: boolean }>,
): Promise<Connection | "no-server" | "too-old"> {
  if (address !== undefined)
    try {
      await NativeAuth.configureInstance({
        instanceUrl: address.url,
        allowInsecureHttp: address.allowInsecureHttp,
      });
    } catch {
      return "no-server";
    }
  // Somebody who closes the page has not signed in; nothing is wrong.
  const { authenticated } = await NativeAuth.authorize().catch(() => ({
    authenticated: false,
  }));
  if (!authenticated) return "signed-out";
  const connection = await connect();
  if (typeof connection === "string") return connection;
  // A server from before this could not give the books back.
  const nowhere = "00000000-0000-7000-8000-000000000000";
  const answer = await connection.fetch(
    `${connection.origin}/api/v1/libraries/${nowhere}/take-back/preview`,
    {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ books: [] }),
    },
  );
  const { code } = (await answer.json().catch(() => ({}))) as {
    readonly code?: unknown;
  };
  return code === "legivum.intake.library_not_found" ? connection : "too-old";
}

async function leave(): Promise<void> {
  // The server may be away; the phone forgets it all the same.
  await NativeAuth.logout().catch(() => undefined);
  await NativeAuth.disconnectInstance();
}
