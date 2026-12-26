import type { AssistantPermission, KeyLifetime } from "../api/accessKeyApi";

export type AccessTermsValue = Readonly<{
  permissions: ReadonlySet<AssistantPermission>;
  lifetime: KeyLifetime;
  password: string;
}>;

export const initialTerms: AccessTermsValue = {
  permissions: new Set<AssistantPermission>([
    "books:read",
    "reading:read",
    "lists:read",
  ]),
  lifetime: 90,
  password: "",
};
