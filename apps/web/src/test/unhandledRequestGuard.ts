type BrowserRequest = Pick<Request, "method" | "url">;

export function isBrowserTestModuleRequest(
  request: BrowserRequest,
  setupModuleUrl: string,
): boolean {
  const url = new URL(request.url);
  const setup = new URL(setupModuleUrl);
  const setupSuffix = "/src/test/browserSetup.ts";
  if (
    request.method !== "GET" ||
    url.origin !== setup.origin ||
    !setup.pathname.endsWith(setupSuffix)
  ) {
    return false;
  }

  // Vitest imports setup files using absolute workspace paths; Vite's ordinary
  // source imports use /src/. Both must stay inside this workspace and origin.
  const workspace = setup.pathname.slice(0, -setupSuffix.length);
  return ["", workspace].some(
    (prefix) =>
      url.pathname.startsWith(`${prefix}/src/`) ||
      url.pathname.startsWith(`${prefix}/node_modules/.vite/`),
  );
}

class UnhandledRequestGuard {
  readonly #requests: string[] = [];

  record(request: BrowserRequest) {
    const url = new URL(request.url);
    this.#requests.push(`${request.method} ${url.origin}${url.pathname}`);
  }

  assertNoUnhandledRequests() {
    if (this.#requests.length === 0) {
      return;
    }

    const label =
      this.#requests.length === 1
        ? "Unhandled browser request"
        : "Unhandled browser requests";
    throw new Error(`${label}: ${this.#requests.join(", ")}`);
  }

  reset() {
    this.#requests.length = 0;
  }
}

export const unhandledRequestGuard = new UnhandledRequestGuard();
