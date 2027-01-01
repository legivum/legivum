/**
 * `AbortSignal.any`, which web views have only since version 116. The app runs
 * from version 111 on, see `minWebViewVersion` in capacitor.config.ts.
 */
export function anySignal(signals: readonly AbortSignal[]): AbortSignal {
  const { any } = AbortSignal as Partial<Pick<typeof AbortSignal, "any">>;
  if (any !== undefined) return any.call(AbortSignal, [...signals]);
  const controller = new AbortController();
  for (const signal of signals) {
    const stop = () => {
      controller.abort(signal.reason);
    };
    if (signal.aborted) stop();
    else
      signal.addEventListener("abort", stop, {
        once: true,
        signal: controller.signal,
      });
  }
  return controller.signal;
}
