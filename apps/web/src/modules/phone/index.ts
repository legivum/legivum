export { BackupReminder } from "./components/BackupReminder";
export { RestoreBackup } from "./components/RestoreBackup";
export { serverOnlyPaths } from "./serverOnlyPaths";

// Only needed on a phone without a server, so only loaded there.
export const loadPhoneRoutes = () => import("./routes/phoneRoutes");
