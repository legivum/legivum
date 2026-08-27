interface ServiceWorkerRegistrar {
  register(
    scriptUrl: string,
    options: RegistrationOptions,
  ): Promise<{ update(): Promise<unknown> }>;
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

  const registration = await environment.serviceWorker.register("/sw.js", {
    scope: "/",
    updateViaCache: "none",
  });
  await registration.update();
}

function browserEnvironment(): PwaRegistrationEnvironment {
  return {
    production: import.meta.env.PROD,
    serviceWorker:
      typeof navigator === "undefined" ? undefined : navigator.serviceWorker,
  };
}
