export { BackupReminder } from "./components/BackupReminder";
export { serverOnlyPaths } from "./serverOnlyPaths";

// Only needed on a phone without a server, so only loaded there.
export const loadPhoneRoutes = () => import("./routes/phoneRoutes");
export const loadPhoneNotices = () => import("./components/PhoneNotices");
export const loadRestoreBackup = () => import("./components/RestoreBackup");
