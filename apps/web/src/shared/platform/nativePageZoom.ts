/**
 * An app does not zoom like a web page. Text still follows the size chosen in
 * the phone's settings.
 */
export function turnOffPageZoom(): void {
  document.documentElement.classList.add("native-app");
  document.querySelector('meta[name="viewport"]')?.setAttribute(
    "content",
    // Without viewport-fit the app no longer reaches the screen's edges.
    "width=device-width, initial-scale=1.0, viewport-fit=cover, maximum-scale=1.0, user-scalable=no",
  );
}
