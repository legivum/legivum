// The list shows on several screens at once: the reading page, every book's
// menu, and an undo that may be pressed on any of them. Whoever changes it says
// so here, and whoever shows it reads it again.
const listeners = new Set<() => void>();

export function announceToReadChange(): void {
  for (const listener of [...listeners]) listener();
}

export function onToReadChange(listener: () => void): () => void {
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}
