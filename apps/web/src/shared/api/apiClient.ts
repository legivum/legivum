import createClient, { type Client } from "openapi-fetch";
import type { components, paths } from "./generated/schema";

export type ApiProblemDetails = components["schemas"]["ApiProblemDetails"];
export type ApiRootResponse = components["schemas"]["ApiRootResponse"];

export type LegivumApiClientOptions = Readonly<{
  baseUrl: string;
  fetch?: typeof globalThis.fetch;
}>;

export type LegivumApiClient = Client<paths>;

export function createLegivumApiClient({
  baseUrl,
  fetch,
}: LegivumApiClientOptions): LegivumApiClient {
  const options = fetch === undefined ? { baseUrl } : { baseUrl, fetch };
  return createClient<paths>(options);
}
