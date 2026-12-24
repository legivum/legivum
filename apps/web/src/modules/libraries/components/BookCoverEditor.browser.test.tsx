import {
  act,
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { I18nextProvider } from "react-i18next";
import { afterEach, expect, it, vi } from "vitest";
import { userEvent } from "vitest/browser";

import { createLegivumApiClient } from "../../../shared/api/apiClient";
import { createAppI18n } from "../../../shared/i18n/i18n";
import { BookCoverEditor } from "./BookCoverEditor";

const libraryId = "11111111-1111-7111-8111-111111111111";
const catalogEntryId = "22222222-2222-7222-8222-222222222222";
const book = { title: "The Republic", author: "Plato" };

afterEach(() => {
  cleanup();
});

async function photo(): Promise<File> {
  const canvas = new OffscreenCanvas(60, 90);
  const context = canvas.getContext("2d");
  if (context === null) throw new Error("No canvas.");
  context.fillStyle = "#b03030";
  context.fillRect(0, 0, 60, 90);
  const blob = await canvas.convertToBlob({ type: "image/png" });
  return new File([blob], "private-cover.png", { type: "image/png" });
}

async function takePhoto(open: string) {
  const canvas = document.createElement("canvas");
  canvas.width = 600;
  canvas.height = 800;
  const context = canvas.getContext("2d");
  if (context === null) throw new Error("No canvas.");
  context.fillStyle = "#0a6";
  context.fillRect(0, 0, 600, 800);
  const stream = canvas.captureStream(10);
  const camera = vi
    .spyOn(navigator.mediaDevices, "getUserMedia")
    .mockResolvedValue(stream);
  await userEvent.click(screen.getByRole("button", { name: open }));
  const take = await screen.findByRole("button", { name: "Take photo" });
  await waitFor(() => {
    expect(take).toBeEnabled();
  });
  await userEvent.click(take);
  await userEvent.click(
    await screen.findByRole(
      "button",
      { name: "Use this photo" },
      { timeout: 10_000 },
    ),
  );
  camera.mockRestore();
  return stream;
}

async function choosePhoto(side: "Photo" | "Spine" = "Photo") {
  await userEvent.click(await screen.findByRole("button", { name: side }));
  fireEvent.change(screen.getByLabelText("Choose a photo"), {
    target: { files: [await photo()] },
  });
  expect(
    await screen.findByRole(
      "button",
      { name: "Top left corner" },
      // The first photo a browser opens can take seconds on slow CI.
      { timeout: 10_000 },
    ),
  ).toBeVisible();
}

function metadata(
  overrides: Partial<{
    revision: number;
    present: boolean;
    canEdit: boolean;
    design: string | null;
    spinePresent: boolean;
  }> = {},
) {
  const present = overrides.present ?? false;
  return Response.json({
    revision: 0,
    canEdit: true,
    width: present ? 1 : null,
    height: present ? 1 : null,
    design: null,
    ...overrides,
    present,
  });
}

async function renderEditor(
  client: ReturnType<typeof createLegivumApiClient>,
  changed = vi.fn(),
  closed = vi.fn(),
) {
  const i18n = await createAppI18n({ storage: window.localStorage });
  const editor = (current: typeof client) => (
    <I18nextProvider i18n={i18n}>
      <BookCoverEditor
        client={current}
        libraryId={libraryId}
        catalogEntryId={catalogEntryId}
        book={book}
        onClose={closed}
        onChanged={changed}
      />
    </I18nextProvider>
  );
  const view = render(editor(client));
  return { view, editor, changed, closed };
}

it("aborts the old upload and ignores its completion after account or instance changes", async () => {
  let completeUpload: ((response: Response) => void) | undefined;
  let uploadRequest: Request | undefined;
  let oldMetadataReads = 0;
  const pendingUpload = new Promise<Response>((resolve) => {
    completeUpload = resolve;
  });
  const firstClient = createLegivumApiClient({
    baseUrl: window.location.origin,
    fetch: (input) => {
      const request = new Request(input);
      if (request.method === "PUT") {
        uploadRequest = request;
        return pendingUpload;
      }
      oldMetadataReads += 1;
      return Promise.resolve(metadata());
    },
  });
  const secondClient = createLegivumApiClient({
    baseUrl: window.location.origin,
    fetch: () => Promise.resolve(metadata({ canEdit: false })),
  });
  const { view, editor, changed } = await renderEditor(firstClient);
  await choosePhoto();
  await userEvent.click(screen.getByRole("button", { name: "Save cover" }));
  // Drawing and encoding the crop on a canvas can take seconds on slow CI.
  await waitFor(
    () => {
      expect(uploadRequest).toBeDefined();
    },
    { timeout: 10_000 },
  );
  view.rerender(editor(secondClient));
  await waitFor(() => {
    expect(screen.queryByLabelText("Choose a photo")).toBeNull();
  });
  await act(async () => {
    completeUpload?.(Response.json({ revision: 1, present: true }));
    await pendingUpload;
  });
  await waitFor(() => {
    expect(uploadRequest?.signal.aborted).toBe(true);
  });
  expect(changed).not.toHaveBeenCalled();
  expect(oldMetadataReads).toBe(1);
  expect(screen.queryByText("Cover saved.")).toBeNull();
});

it.each(["upload", "remove", "design"])(
  "aborts a pending %s when the editor closes",
  async (action) => {
    let complete: ((response: Response) => void) | undefined;
    let mutation: Request | undefined;
    const pending = new Promise<Response>((resolve) => {
      complete = resolve;
    });
    const apiClient = createLegivumApiClient({
      baseUrl: window.location.origin,
      fetch: (input) => {
        const request = new Request(input);
        if (request.method !== "GET") {
          mutation = request;
          return pending;
        }
        return Promise.resolve(metadata({ revision: 1, present: true }));
      },
    });
    const { view, changed } = await renderEditor(apiClient);
    if (action === "upload") {
      await choosePhoto();
      await userEvent.click(screen.getByRole("button", { name: "Save cover" }));
    } else if (action === "remove") {
      await userEvent.click(
        await screen.findByRole("button", { name: "Remove cover" }),
      );
    } else {
      await userEvent.click(
        await screen.findByRole("button", { name: "Design" }),
      );
      await userEvent.click(
        screen.getByRole("button", { name: "Use this design" }),
      );
    }
    await waitFor(
      () => {
        expect(mutation).toBeDefined();
      },
      { timeout: 10_000 },
    );
    view.unmount();
    await act(async () => {
      complete?.(Response.json({ revision: 2, present: true }));
      await pending;
    });
    expect(mutation?.signal.aborted).toBe(true);
    expect(changed).not.toHaveBeenCalled();
  },
);

it("uploads the cropped cover as a JPEG and refreshes the revision", async () => {
  let revision = 0;
  const writes: Request[] = [];
  const apiClient = createLegivumApiClient({
    baseUrl: window.location.origin,
    fetch: (input) => {
      const request = new Request(input);
      if (request.method === "PUT") {
        writes.push(request);
        revision = 1;
        return Promise.resolve(Response.json({ revision, present: true }));
      }
      return Promise.resolve(metadata({ revision, present: revision > 0 }));
    },
  });
  const { changed } = await renderEditor(apiClient);
  await choosePhoto();
  await userEvent.click(screen.getByRole("button", { name: "Whole photo" }));
  await userEvent.click(screen.getByRole("button", { name: "Save cover" }));
  await waitFor(
    () => {
      expect(screen.getByText("Cover saved.")).toBeVisible();
    },
    { timeout: 10_000 },
  );
  expect(changed).toHaveBeenCalledOnce();
  expect(writes).toHaveLength(1);
  const request = writes[0];
  if (request === undefined) throw new Error("The cover upload was not sent.");
  expect(request.headers.get("Content-Type")).toBe("image/jpeg");
  expect(request.headers.get("Idempotency-Key")).toMatch(/^[0-9a-f-]{36}$/u);
  expect(request.url).toContain("expectedRevision=0");
  const bytes = new Uint8Array(await request.arrayBuffer());
  expect([bytes[0], bytes[1]]).toEqual([0xff, 0xd8]);
  expect(request.url).not.toContain("private-cover");
  // The corners go once the cover is saved.
  expect(screen.queryByRole("button", { name: "Top left corner" })).toBeNull();
});

it("saves and removes the spine without touching the cover", async () => {
  let revision = 1;
  let spinePresent = false;
  const writes: string[] = [];
  const apiClient = createLegivumApiClient({
    baseUrl: window.location.origin,
    fetch: (input) => {
      const request = new Request(input);
      if (request.method !== "GET") {
        writes.push(
          `${request.method} ${new URL(request.url).pathname.split("/").slice(-2).join("/")}`,
        );
        revision += 1;
        spinePresent = request.method === "PUT";
        return Promise.resolve(
          Response.json({ revision, present: true, spinePresent }),
        );
      }
      return Promise.resolve(
        metadata({ revision, present: true, spinePresent }),
      );
    },
  });
  await renderEditor(apiClient);
  await choosePhoto("Spine");
  await userEvent.click(screen.getByRole("button", { name: "Save spine" }));
  await userEvent.click(
    await screen.findByRole(
      "button",
      { name: "Remove spine" },
      { timeout: 10_000 },
    ),
  );
  await waitFor(() => {
    expect(writes).toEqual(["PUT cover/spine", "DELETE cover/spine"]);
  });
});

it("saves a chosen design and can return to the automatic one", async () => {
  let design: string | null = null;
  let revision = 0;
  const writes: { url: string; body: unknown }[] = [];
  const apiClient = createLegivumApiClient({
    baseUrl: window.location.origin,
    fetch: async (input) => {
      const request = new Request(input);
      if (request.method === "PUT") {
        const body = (await request.json()) as { design: string | null };
        writes.push({ url: request.url, body });
        design = body.design;
        revision += 1;
        return Response.json({ revision, present: false, design });
      }
      return metadata({ revision, design });
    },
  });
  const { changed } = await renderEditor(apiClient);

  await userEvent.click(await screen.findByRole("button", { name: "Band" }));
  await userEvent.click(screen.getByRole("button", { name: "Teal" }));
  expect(screen.getByRole("button", { name: "Band" })).toHaveAttribute(
    "aria-pressed",
    "true",
  );
  await userEvent.click(
    screen.getByRole("button", { name: "Use this design" }),
  );
  expect(await screen.findByText("Design saved.")).toBeVisible();
  expect(writes[0]?.url).toContain("/cover/design?expectedRevision=0");
  expect(writes[0]?.body).toEqual({ design: "band:7" });

  await userEvent.click(
    await screen.findByRole("button", { name: "Back to automatic" }),
  );
  await waitFor(() => {
    expect(writes[1]?.body).toEqual({ design: null });
  });
  expect(writes[1]?.url).toContain("expectedRevision=1");
  await waitFor(() => {
    expect(changed).toHaveBeenCalledTimes(2);
  });
});

it("refuses a file the device cannot open as an image", async () => {
  const apiClient = createLegivumApiClient({
    baseUrl: window.location.origin,
    fetch: () => Promise.resolve(metadata()),
  });
  await renderEditor(apiClient);
  await userEvent.click(await screen.findByRole("button", { name: "Photo" }));
  fireEvent.change(screen.getByLabelText("Choose a photo"), {
    target: {
      files: [
        new File([new Uint8Array([1, 2])], "x.png", { type: "image/png" }),
      ],
    },
  });
  expect(
    await screen.findByText(
      "This image could not be opened. Choose another photo.",
    ),
  ).toBeVisible();
  expect(screen.queryByRole("button", { name: "Save cover" })).toBeNull();
});

it("does not offer a front photo that opens late as the spine", async () => {
  const open = globalThis.createImageBitmap.bind(globalThis);
  let release: (() => void) | undefined;
  const slow = vi
    .spyOn(globalThis, "createImageBitmap")
    .mockImplementation(async (source: ImageBitmapSource) => {
      await new Promise<void>((resolve) => {
        release = resolve;
      });
      return open(source);
    });
  await renderEditor(
    createLegivumApiClient({
      baseUrl: window.location.origin,
      fetch: () => Promise.resolve(metadata()),
    }),
  );
  await userEvent.click(await screen.findByRole("button", { name: "Photo" }));
  fireEvent.change(screen.getByLabelText("Choose a photo"), {
    target: { files: [await photo()] },
  });
  await waitFor(() => {
    expect(release).toBeDefined();
  });
  await userEvent.click(screen.getByRole("button", { name: "Spine" }));
  const revoked = vi.spyOn(URL, "revokeObjectURL");
  release?.();
  await waitFor(
    () => {
      expect(revoked).toHaveBeenCalled();
    },
    { timeout: 10_000 },
  );
  expect(screen.queryByRole("button", { name: "Save spine" })).toBeNull();
  slow.mockRestore();
});

it.each([
  ["Photo", "Photograph the cover", "Save cover", "Cover saved.", "front"],
  ["Spine", "Photograph the spine", "Save spine", "Cover saved.", "spine"],
])(
  "saves a %s from the camera at once, and keeps it when that fails",
  async (tab, open, save, saved, side) => {
    const writes: Request[] = [];
    const { changed } = await renderEditor(
      createLegivumApiClient({
        baseUrl: window.location.origin,
        fetch: (input) => {
          const request = new Request(input);
          if (request.method === "GET")
            return Promise.resolve(metadata({ revision: writes.length }));
          writes.push(request);
          return writes.length === 1
            ? Promise.reject(new TypeError("offline"))
            : Promise.resolve(Response.json({ revision: 1, present: true }));
        },
      }),
    );
    await userEvent.click(await screen.findByRole("button", { name: tab }));
    const stream = await takePhoto(open);

    const retry = await screen.findByRole("button", { name: save });
    await waitFor(() => {
      expect(retry).toBeEnabled();
    });
    expect(writes).toHaveLength(1);
    expect(changed).not.toHaveBeenCalled();
    expect(stream.getTracks().every((t) => t.readyState === "ended")).toBe(
      true,
    );

    await userEvent.click(retry);
    expect(await screen.findByText(saved)).toBeVisible();
    expect(changed).toHaveBeenCalledOnce();
    expect(writes).toHaveLength(2);
    expect(writes[1]?.headers.get("Idempotency-Key")).toBe(
      writes[0]?.headers.get("Idempotency-Key"),
    );
    expect(writes[1]?.url.includes("/cover/spine")).toBe(side === "spine");
    expect(screen.queryByRole("button", { name: save })).toBeNull();
  },
);

it("returns to the editor when the camera is closed", async () => {
  const { closed } = await renderEditor(
    createLegivumApiClient({
      baseUrl: window.location.origin,
      fetch: () => Promise.resolve(metadata()),
    }),
  );
  vi.spyOn(navigator.mediaDevices, "getUserMedia").mockRejectedValueOnce(
    new DOMException("no", "NotAllowedError"),
  );
  await userEvent.click(await screen.findByRole("button", { name: "Photo" }));
  await userEvent.click(
    screen.getByRole("button", { name: "Photograph the cover" }),
  );
  expect(
    await screen.findByText(/Camera permission was denied/u),
  ).toBeVisible();
  await userEvent.click(screen.getByRole("button", { name: "Close" }));
  expect(
    await screen.findByRole("button", { name: "Photograph the cover" }),
  ).toBeVisible();
  expect(closed).not.toHaveBeenCalled();
});

it("stays open when the reader backs out of the file picker", async () => {
  const { closed } = await renderEditor(
    createLegivumApiClient({
      baseUrl: window.location.origin,
      fetch: () => Promise.resolve(metadata()),
    }),
  );
  await userEvent.click(await screen.findByRole("button", { name: "Photo" }));
  // Browsers send this event from the input, and it bubbles.
  screen
    .getByLabelText("Choose a photo")
    .dispatchEvent(new Event("cancel", { bubbles: true }));
  expect(closed).not.toHaveBeenCalled();
});
