import type { KeyLifetime } from "../api/accessKeyApi";
import {
  readOnly,
  type PermissionArea,
  type Permissions,
} from "../permissionAreas";

export type AccessTermsValue = Readonly<{
  permissions: Permissions;
  lifetime: KeyLifetime;
  password: string;
}>;

export function initialTerms(
  areas: readonly PermissionArea[],
): AccessTermsValue {
  return { permissions: readOnly(areas), lifetime: 90, password: "" };
}
