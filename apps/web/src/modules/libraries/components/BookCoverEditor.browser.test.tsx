import {
  cleanup,
  act,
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

afterEach(() => {
  cleanup();
});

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
      return Promise.resolve(
        Response.json({
          revision: 0,
          present: false,
          canEdit: true,
          width: null,
          height: null,
        }),
      );
    },
  });
  const secondClient = createLegivumApiClient({
    baseUrl: window.location.origin,
    fetch: () =>
      Promise.resolve(
        Response.json({
          revision: 0,
          present: false,
          canEdit: false,
          width: null,
          height: null,
        }),
      ),
  });
  const changed = vi.fn();
  const i18n = await createAppI18n({ storage: window.localStorage });
  const editor = (client: typeof firstClient) => (
    <I18nextProvider i18n={i18n}>
      <BookCoverEditor
        client={client}
        libraryId={libraryId}
        catalogEntryId={catalogEntryId}
        onClose={vi.fn()}
        onChanged={changed}
      />
    </I18nextProvider>
  );
  const view = render(editor(firstClient));
  fireEvent.change(await screen.findByLabelText("Choose a JPEG or PNG"), {
    target: {
      files: [
        new File([new Uint8Array([1, 2])], "cover.png", { type: "image/png" }),
      ],
    },
  });
  await userEvent.click(screen.getByRole("button", { name: "Save cover" }));
  await waitFor(() => {
    expect(uploadRequest).toBeDefined();
  });
  view.rerender(editor(secondClient));
  await waitFor(() => {
    expect(screen.queryByLabelText("Choose a JPEG or PNG")).toBeNull();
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

it.each(["upload", "remove"])(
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
        return Promise.resolve(
          Response.json({
            revision: 1,
            present: true,
            canEdit: true,
            width: 1,
            height: 1,
          }),
        );
      },
    });
    const changed = vi.fn();
    const i18n = await createAppI18n({ storage: window.localStorage });
    const view = render(
      <I18nextProvider i18n={i18n}>
        <BookCoverEditor
          client={apiClient}
          libraryId={libraryId}
          catalogEntryId={catalogEntryId}
          onClose={vi.fn()}
          onChanged={changed}
        />
      </I18nextProvider>,
    );
    const input = await screen.findByLabelText("Choose a JPEG or PNG");
    if (action === "upload")
      fireEvent.change(input, {
        target: {
          files: [
            new File([new Uint8Array([1])], "cover.png", { type: "image/png" }),
          ],
        },
      });
    await userEvent.click(
      screen.getByRole("button", {
        name: action === "upload" ? "Save cover" : "Remove cover",
      }),
    );
    await waitFor(() => {
      expect(mutation).toBeDefined();
    });
    view.unmount();
    await act(async () => {
      complete?.(Response.json({ revision: 2, present: action === "upload" }));
      await pending;
    });
    expect(mutation?.signal.aborted).toBe(true);
    expect(changed).not.toHaveBeenCalled();
  },
);

it("sends selected cover bytes through the authenticated typed client and refreshes revision", async () => {
  const bytes = new Uint8Array([0xff, 0xd8, 0xff, 0xd9]);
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
      return Promise.resolve(
        Response.json({
          revision,
          present: revision > 0,
          canEdit: true,
          width: revision > 0 ? 1 : null,
          height: revision > 0 ? 1 : null,
        }),
      );
    },
  });
  const changed = vi.fn();
  const i18n = await createAppI18n({ storage: window.localStorage });
  render(
    <I18nextProvider i18n={i18n}>
      <BookCoverEditor
        client={apiClient}
        libraryId={libraryId}
        catalogEntryId={catalogEntryId}
        onClose={vi.fn()}
        onChanged={changed}
      />
    </I18nextProvider>,
  );
  const input = await screen.findByLabelText("Choose a JPEG or PNG");
  fireEvent.change(input, {
    target: {
      files: [new File([bytes], "private-cover.jpg", { type: "image/jpeg" })],
    },
  });
  await userEvent.click(screen.getByRole("button", { name: "Save cover" }));
  await waitFor(() => {
    expect(screen.getByText("Cover saved.")).toBeVisible();
  });
  expect(changed).toHaveBeenCalledOnce();
  expect(writes).toHaveLength(1);
  const request = writes[0];
  if (request === undefined) throw new Error("The cover upload was not sent.");
  expect(request.headers.get("Content-Type")).toBe("image/jpeg");
  expect(request.headers.get("Idempotency-Key")).toMatch(/^[0-9a-f-]{36}$/u);
  expect(request.url).toContain("expectedRevision=0");
  expect(new Uint8Array(await request.arrayBuffer())).toEqual(bytes);
  expect(request.url).not.toContain("private-cover.jpg");
});
