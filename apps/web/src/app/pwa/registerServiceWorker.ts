interface ServiceWorkerRegistrar {
  register(scriptUrl: string, options: RegistrationOptions): Promise<unknown>;
}

interface PwaRegistrationEnvironment {
  readonly production: boolean;
  readonly serviceWorker: ServiceWorkerRegistrar | undefined;
}

export async function registerPwaServiceWorker(
  environment: PwaRegistrationEnvironment = browserEnvironment(),
): Promise<void> {
  if (!environment.production || environment.serviceWorker === undefined) {
    return;
  }

  await environment.serviceWorker.register("/sw.js", {
    scope: "/",
    updateViaCache: "none",
  });
}

function browserEnvironment(): PwaRegistrationEnvironment {
  return {
    production: import.meta.env.PROD,
    serviceWorker:
      typeof navigator === "undefined" ? undefined : navigator.serviceWorker,
  };
}
