type CapacitorRuntime = Readonly<{
  getPlatform?: () => string;
}>;

export function isNativeAndroidApp(): boolean {
  if (typeof window === "undefined") return false;
  const runtime = (window as Window & { Capacitor?: CapacitorRuntime })
    .Capacitor;
  return runtime?.getPlatform?.() === "android";
}
