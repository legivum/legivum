import { isNativeAndroidApp } from "./runtimePlatform";

/** Hands a text file to the reader. `false` when they chose no place for it. */
export async function saveTextFile(
  name: string,
  mimeType: string,
  text: string,
): Promise<boolean> {
  if (isNativeAndroidApp()) {
    // Android's web view does not download; the app asks where to put the file.
    const { FileSave } = await import("./nativeFileSave");
    return (await FileSave.save({ name, mimeType, text })).saved;
  }
  download(name, new Blob([text], { type: mimeType }));
  return true;
}

/** Hands any file to the reader. `false` when they chose no place for it. */
export async function saveFile(file: File): Promise<boolean> {
  if (isNativeAndroidApp()) {
    const { FileSave } = await import("./nativeFileSave");
    const { name, type: mimeType } = file;
    const base64 = await toBase64(file);
    return (await FileSave.save({ name, mimeType, base64 })).saved;
  }
  download(file.name, file);
  return true;
}

/** Whether the device can pass files to other apps. Needs encryption in browsers. */
export function canShareFile(file: File): boolean {
  if (isNativeAndroidApp()) return true;
  // Neither function exists at an address without encryption.
  const { canShare, share } = navigator as Partial<Navigator>;
  return (
    share !== undefined && canShare?.call(navigator, { files: [file] }) === true
  );
}

/** Opens the device's own share window. Closing it is not a failure. */
export async function shareFile(file: File): Promise<void> {
  if (isNativeAndroidApp()) {
    // Android's web view has no share window of its own.
    const { FileSave } = await import("./nativeFileSave");
    const { name, type: mimeType } = file;
    await FileSave.share({ name, mimeType, base64: await toBase64(file) });
    return;
  }
  try {
    await navigator.share({ files: [file] });
  } catch (error) {
    if (!(error instanceof DOMException && error.name === "AbortError"))
      throw error;
  }
}

function download(name: string, content: Blob) {
  const url = URL.createObjectURL(content);
  const link = document.createElement("a");
  link.href = url;
  link.download = name;
  document.body.append(link);
  link.click();
  link.remove();
  // Some browsers start reading after the click has returned.
  window.setTimeout(() => {
    URL.revokeObjectURL(url);
  }, 60_000);
}

async function toBase64(content: Blob): Promise<string> {
  const reader = new FileReader();
  const read = new Promise<string>((resolve, reject) => {
    reader.onload = () => {
      resolve(reader.result as string);
    };
    reader.onerror = () => {
      reject(reader.error ?? new Error("The file could not be read."));
    };
  });
  reader.readAsDataURL(content);
  const address = await read;
  return address.slice(address.indexOf(",") + 1);
}
