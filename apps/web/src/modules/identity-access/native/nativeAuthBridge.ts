import { registerPlugin } from "@capacitor/core";

export type NativeConfiguration = Readonly<{
  instanceOrigin?: string;
  hasRefreshToken: boolean;
}>;

export type NativeAccessToken =
  | Readonly<{
      authenticated: true;
      accessToken: string;
      expiresAtMillis: number;
    }>
  | Readonly<{ authenticated: false }>;

interface NativeAuthPlugin {
  getConfiguration(): Promise<NativeConfiguration>;
  configureInstance(options: {
    instanceUrl: string;
    allowInsecureHttp: boolean;
  }): Promise<{ instanceOrigin: string }>;
  disconnectInstance(): Promise<void>;
  authorize(): Promise<NativeAccessToken>;
  getAccessToken(): Promise<NativeAccessToken>;
  logout(): Promise<void>;
}

export const NativeAuth = registerPlugin<NativeAuthPlugin>("NativeAuth");
