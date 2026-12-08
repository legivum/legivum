import { cleanup, render, waitFor } from "@testing-library/react";
import { afterEach, expect, it, vi } from "vitest";

import { createLegivumApiClient } from "../../../shared/api/apiClient";
import { PrivateBookCover } from "./PrivateBookCover";

const libraryId = "11111111-1111-7111-8111-111111111111";
const catalogEntryId = "22222222-2222-7222-8222-222222222222";
const jpeg = new Uint8Array([0xff, 0xd8, 0xff, 0xd9]);

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
});

function client(fetch: typeof globalThis.fetch) {
  return createLegivumApiClient({ baseUrl: window.location.origin, fetch });
}

function coverResponse(present: boolean): Response {
  return Response.json({
    revision: present ? 1 : 0,
    present,
    canEdit: true,
    width: present ? 1 : null,
    height: present ? 1 : null,
  });
}

function coverContent(): Response {
  return new Response(jpeg, {
    status: 200,
    headers: { "Content-Type": "image/jpeg" },
  });
}

it("revokes private object URLs when the authenticated client changes", async () => {
  const revoke = vi.spyOn(URL, "revokeObjectURL");
  const firstClient = client((input) =>
    Promise.resolve(
      new Request(input).url.endsWith("/content")
        ? coverContent()
        : coverResponse(true),
    ),
  );
  const secondClient = client(() => Promise.resolve(coverResponse(false)));
  const props = {
    libraryId,
    catalogEntryId,
    refreshVersion: 0,
    offline: false,
  };
  const view = render(<PrivateBookCover client={firstClient} {...props} />);
  await waitFor(() => {
    expect(view.container.querySelector("img")?.src).toMatch(/^blob:/u);
  });
  const firstUrl = view.container.querySelector("img")?.src;
  view.rerender(<PrivateBookCover client={secondClient} {...props} />);
  await waitFor(() => {
    expect(view.container.querySelector("img")).toBeNull();
  });
  expect(revoke).toHaveBeenCalledWith(firstUrl);
});

it("does not attach a late cover response after account or instance change", async () => {
  let completeOldContent: ((response: Response) => void) | undefined;
  const oldContent = new Promise<Response>((resolve) => {
    completeOldContent = resolve;
  });
  const firstClient = client((input) =>
    new Request(input).url.endsWith("/content")
      ? oldContent
      : Promise.resolve(coverResponse(true)),
  );
  const secondClient = client(() => Promise.resolve(coverResponse(false)));
  const create = vi.spyOn(URL, "createObjectURL");
  const props = {
    libraryId,
    catalogEntryId,
    refreshVersion: 0,
    offline: false,
  };
  const view = render(<PrivateBookCover client={firstClient} {...props} />);
  await waitFor(() => {
    expect(completeOldContent).toBeDefined();
  });
  view.rerender(<PrivateBookCover client={secondClient} {...props} />);
  completeOldContent?.(coverContent());
  await waitFor(() => {
    expect(view.container.querySelector("img")).toBeNull();
  });
  expect(create).not.toHaveBeenCalled();
});
