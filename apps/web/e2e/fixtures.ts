import { expect, test as base } from "@playwright/test";

const applicationOrigin = "http://127.0.0.1:4173";

export const test = base.extend<{ blockExternalRequests: boolean }>({
  blockExternalRequests: [
    async ({ context }, use) => {
      await context.route(/https?:\/\/.*/, async (route) => {
        const requestOrigin = new URL(route.request().url()).origin;

        if (requestOrigin === applicationOrigin) {
          await route.continue();
          return;
        }

        await route.abort("blockedbyclient");
      });

      await use(true);
    },
    { auto: true },
  ],
});

export { expect };
