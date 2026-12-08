import { isNativeAndroidApp } from "../../shared/platform/runtimePlatform";

interface ServiceWorkerRegistrar {
  register(
    scriptUrl: string,
    options: RegistrationOptions,
  ): Promise<{ update(): Promise<unknown> }>;
  getRegistrations(): Promise<readonly { unregister(): Promise<boolean> }[]>;
}

interface CacheStore {
  keys(): Promise<string[]>;
  delete(name: string): Promise<boolean>;
}

interface PwaRegistrationEnvironment {
  readonly production: boolean;
  // The Android app serves its files from the APK, so a service worker only
  // delays updates by one launch (it answers with the previous shell).
  readonly native: boolean;
  readonly serviceWorker: ServiceWorkerRegistrar | undefined;
  readonly caches?: CacheStore | undefined;
}

// Caches owned by the service worker: Workbox precache and the OCR runtime.
const workerCache = /^(?:workbox-|legivum-)/u;

export async function registerPwaServiceWorker(
  environment: PwaRegistrationEnvironment = browserEnvironment(),
): Promise<void> {
  if (!environment.production || environment.serviceWorker === undefined) {
    return;
  }

  if (environment.native) {
    const registrations = await environment.serviceWorker.getRegistrations();
    await Promise.all(
      registrations.map((registration) => registration.unregister()),
    );
    const store = environment.caches;
    if (store !== undefined) {
      const names = await store.keys();
      await Promise.all(
        names
          .filter((name) => workerCache.test(name))
          .map((name) => store.delete(name)),
      );
    }
    return;
  }

  const registration = await environment.serviceWorker.register("/sw.js", {
    scope: "/",
    updateViaCache: "none",
  });
  await registration.update();
}

function browserEnvironment(): PwaRegistrationEnvironment {
  return {
    production: import.meta.env.PROD,
    native: isNativeAndroidApp(),
    serviceWorker:
      typeof navigator === "undefined" ? undefined : navigator.serviceWorker,
    caches: typeof caches === "undefined" ? undefined : caches,
  };
}
