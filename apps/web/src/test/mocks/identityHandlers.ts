import { delay, HttpResponse, http, type HttpHandler } from "msw";

export const mockAccount = {
  accountId: "00000000-0000-0000-0000-0000000000a1",
  username: "FirstAdmin",
  isInstanceAdmin: true,
  csrfToken: "csrf-token-value",
} as const;

function problem(status: number, code: string) {
  return HttpResponse.json(
    { status, code, traceId: "trace-test" },
    { status, headers: { "content-type": "application/problem+json" } },
  );
}

export function authenticatedMe(
  account: Partial<typeof mockAccount> = {},
): HttpHandler {
  return http.get("/api/v1/auth/me", () =>
    HttpResponse.json({ ...mockAccount, ...account }),
  );
}

export function unauthenticatedMe(): HttpHandler {
  return http.get("/api/v1/auth/me", () =>
    problem(401, "legivum.identity.unauthorized"),
  );
}

export function erroringMe(): HttpHandler {
  return http.get("/api/v1/auth/me", () =>
    problem(500, "legivum.identity.error"),
  );
}

export function setupStatus(
  setupRequired: boolean,
  acceptsCode = false,
): HttpHandler {
  return http.get("/api/v1/setup/status", () =>
    HttpResponse.json({ setupRequired, acceptsCode }),
  );
}

export function loginSucceeds(
  account: Partial<typeof mockAccount> = {},
): HttpHandler {
  return http.post("/api/v1/auth/login", () =>
    HttpResponse.json({ ...mockAccount, ...account }),
  );
}

export function loginInvalid(): HttpHandler {
  return http.post("/api/v1/auth/login", () =>
    problem(401, "legivum.identity.unauthorized"),
  );
}

export function loginRateLimited(): HttpHandler {
  return http.post("/api/v1/auth/login", () =>
    problem(429, "legivum.identity.login_rate_limited"),
  );
}

export function setupCompletes(
  onRequest?: (body: unknown) => void,
): HttpHandler {
  return http.post("/api/v1/setup/complete", async ({ request }) => {
    onRequest?.(await request.clone().json());
    return HttpResponse.json({ ...mockAccount });
  });
}

export function setupRejected(): HttpHandler {
  return http.post("/api/v1/setup/complete", () =>
    problem(400, "legivum.identity.setup_invalid"),
  );
}

export function logoutSucceeds(
  onRequest?: (csrfToken: string | null) => void,
): HttpHandler {
  return http.post("/api/v1/auth/logout", ({ request }) => {
    onRequest?.(request.headers.get("x-csrf-token"));
    return new HttpResponse(null, { status: 204 });
  });
}

export function logoutFails(): HttpHandler {
  return http.post("/api/v1/auth/logout", () =>
    problem(500, "legivum.identity.error"),
  );
}

export function logoutAnswers(status: number): HttpHandler {
  return http.post("/api/v1/auth/logout", () =>
    problem(status, "legivum.identity.error"),
  );
}

export function meAnswers(status: number): HttpHandler {
  return http.get("/api/v1/auth/me", () =>
    problem(status, "legivum.identity.error"),
  );
}

export function unreachableMe(): HttpHandler {
  return http.get("/api/v1/auth/me", () => HttpResponse.error());
}

export function captivePortalMe(): HttpHandler {
  return http.get("/api/v1/auth/me", () =>
    HttpResponse.html("<title>Sign in to the network</title>"),
  );
}

export function stalledMe(): HttpHandler {
  return http.get("/api/v1/auth/me", async () => {
    await delay("infinite");
    return HttpResponse.error();
  });
}
