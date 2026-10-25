import {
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

afterEach(() => {
  cleanup();
});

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
