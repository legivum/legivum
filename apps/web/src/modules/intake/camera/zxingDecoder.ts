import { BarcodeFormat, BrowserMultiFormatOneDReader } from "@zxing/browser";

import type { CameraDecoder } from "./isbnCameraScanner";

// Only the striped barcodes are taken from the library; its square codes would
// make up most of what the browser has to download.
type Hints = NonNullable<
  ConstructorParameters<typeof BrowserMultiFormatOneDReader>[0]
>;
// `DecodeHintType.POSSIBLE_FORMATS`, which the browser package does not export.
const POSSIBLE_FORMATS = 2;

export function createZxingDecoder(): CameraDecoder {
  const hints: Hints = new Map([[POSSIBLE_FORMATS, [BarcodeFormat.EAN_13]]]);
  const reader = new BrowserMultiFormatOneDReader(hints);
  return {
    async decode(constraints, preview, onValue) {
      const controls = await reader.decodeFromConstraints(
        constraints,
        preview,
        (result) => {
          if (result !== undefined) onValue(result.getText());
        },
      );
      return {
        stop: () => {
          controls.stop();
        },
      };
    },
  };
}
