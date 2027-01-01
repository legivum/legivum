import { deriveLocalPartitionName } from "../../offline/dexieLocalDataStore";
import type {
  LocalDataScope,
  LocalDataStore,
} from "../../offline/localDataStore";
import { isNativeAndroidApp } from "../../shared/platform/runtimePlatform";
import { ServerLayer } from "./serverLayer";

/**
 * Opens what the phone or browser keeps for one account on one server. In the
 * app that is a file of its own; a browser keeps it with the saved books.
 */
export async function openServerLayer(
  scope: LocalDataScope,
  saved: LocalDataStore,
): Promise<{ readonly layer: ServerLayer; readonly close: () => void }> {
  const partition = await deriveLocalPartitionName(scope);
  if (isNativeAndroidApp()) {
    const { nativeAccountStore } = await import("../nativeLocalStore");
    const layer = await ServerLayer.open({
      origin: scope.instanceOrigin,
      store: nativeAccountStore(partition.slice(-64)),
    });
    await takeOver(layer, saved);
    return {
      layer,
      close: () => {
        layer.close();
      },
    };
  }

  const name = `legivum-layer-${partition.slice(-64)}`;
  const channel =
    typeof BroadcastChannel === "undefined" ? null : new BroadcastChannel(name);
  // Missing outside secure contexts, whatever the DOM types say.
  const { locks } = navigator as { locks?: LockManager };
  const layer = await ServerLayer.open({
    origin: scope.instanceOrigin,
    store: {
      load: () => saved.readLayer(),
      commit: async (changes) => {
        await saved.writeLayer(changes);
        channel?.postMessage("changed");
      },
    },
    ...(locks === undefined
      ? {}
      : {
          exclusively: <T>(work: () => Promise<T>) =>
            locks.request(name, work) as Promise<T>,
        }),
  });
  if (channel !== null)
    channel.onmessage = () => {
      layer.forget();
    };
  await takeOver(layer, saved);
  return {
    layer,
    close: () => {
      channel?.close();
      layer.close();
    },
  };
}

/** Progress that waited in the list from before the layer. */
async function takeOver(layer: ServerLayer, saved: LocalDataStore) {
  for (const waiting of await saved.listReadingProgressOutbox()) {
    const { operationId, readingId, createdAt } = waiting;
    const taken = await layer.takeProgressOver(
      operationId,
      {
        readingAttemptId: waiting.readingAttemptId,
        expectedRevision: waiting.expectedRevision,
        unit: waiting.unit,
        value: waiting.value,
        observedAt: waiting.observedAt,
      },
      readingId,
      createdAt,
    );
    if (taken) await saved.forgetReadingProgress(operationId);
  }
}
