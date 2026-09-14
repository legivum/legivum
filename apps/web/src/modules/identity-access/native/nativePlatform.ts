type CapacitorRuntime = Readonly<{
  getPlatform?: () => string;
}>;

export function isNativeAndroidApp(): boolean {
  const runtime = (window as Window & { Capacitor?: CapacitorRuntime })
    .Capacitor;
  return runtime?.getPlatform?.() === "android";
}
