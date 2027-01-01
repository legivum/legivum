export { BackupReminder } from "./components/BackupReminder";
export { PhoneNotices } from "./components/PhoneNotices";
export { serverOnlyPaths } from "./serverOnlyPaths";

// Only needed on a phone without a server, so only loaded there.
export const loadPhoneRoutes = () => import("./routes/phoneRoutes");
export const loadRestoreBackup = () => import("./components/RestoreBackup");
