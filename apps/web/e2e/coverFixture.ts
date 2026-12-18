import type { Page } from "@playwright/test";

export async function createCoverPng(page: Page): Promise<Buffer> {
  const encoded = await page.evaluate(() => {
    const canvas = document.createElement("canvas");
    canvas.width = 40;
    canvas.height = 60;
    const context = canvas.getContext("2d");
    if (context === null) throw new Error("Canvas is unavailable.");
    context.fillStyle = "#546b51";
    context.fillRect(0, 0, 40, 60);
    return canvas.toDataURL("image/png").split(",").at(1);
  });
  if (encoded === undefined) throw new Error("PNG encoding failed.");
  const bytes = Buffer.from(encoded, "base64");
  if (bytes.length === 0) throw new Error("PNG is empty.");
  return bytes;
}
