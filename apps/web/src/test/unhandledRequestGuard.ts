type BrowserRequest = Pick<Request, "method" | "url">;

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
