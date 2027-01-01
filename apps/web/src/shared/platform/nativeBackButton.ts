// Android's back button. The native shell (MainActivity) asks the page first
// by dispatching this cancelable event: an open menu or dialog closes and the
// event is cancelled. Otherwise the shell walks back through the WebView
// history and, on the first screen, leaves the app.
export const nativeBackEvent = "legivum:back";

export function handleNativeBack(event: Event): void {
  let menu: Element | null = null;
  try {
    menu = document.querySelector(":popover-open");
  } catch {
    // A WebView without popover support; its menus are looked for below.
  }
  if (menu instanceof HTMLElement) {
    menu.hidePopover();
    event.preventDefault();
    return;
  }
  const plainMenu = document.querySelector(
    ".menu--without-popover:not([hidden])",
  );
  if (plainMenu !== null) {
    plainMenu.dispatchEvent(
      new KeyboardEvent("keydown", { key: "Escape", bubbles: true }),
    );
    event.preventDefault();
    return;
  }
  const dialogs = document.querySelectorAll<HTMLDialogElement>("dialog[open]");
  const dialog = dialogs[dialogs.length - 1];
  if (dialog !== undefined) {
    // The same path as Escape: the dialog decides whether it may close now.
    dialog.dispatchEvent(new Event("cancel", { cancelable: true }));
    event.preventDefault();
  }
}

export function installNativeBackHandling(): void {
  window.addEventListener(nativeBackEvent, handleNativeBack);
}
