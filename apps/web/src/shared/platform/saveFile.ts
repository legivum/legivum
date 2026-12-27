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
  const url = URL.createObjectURL(new Blob([text], { type: mimeType }));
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
  return true;
}
