import { readFileSync } from "node:fs";

import { expect, it } from "vitest";

import { coveredChanges, coveredQuestions } from "./layer/outgoing";
import { operationKinds } from "./operationKinds";

const contract = JSON.parse(
  readFileSync(
    new URL("../../../../contracts/openapi/v1.json", import.meta.url),
    "utf8",
  ),
) as {
  readonly paths: Readonly<
    Record<string, Readonly<Record<string, { readonly operationId?: string }>>>
  >;
};
const operations = Object.entries(contract.paths).flatMap(([path, methods]) =>
  Object.entries(methods).flatMap(([method, { operationId }]) =>
    operationId === undefined ? [] : [{ operationId, method, path }],
  ),
);

it("gives every operation of the API one kind, and no other", () => {
  expect(Object.keys(operationKinds).sort()).toEqual(
    operations.map(({ operationId }) => operationId).sort(),
  );
});

it("lets only personal operations into the layer and its queue", () => {
  for (const { operation } of [...coveredChanges, ...coveredQuestions])
    expect([operation, operationKinds[operation]]).toEqual([
      operation,
      "personal",
    ]);
});

it("names the operation that a path of the layer really is", () => {
  const plain = (path: string) => path.replaceAll(/\{[^}]+\}|:[a-z]+/giu, "*");
  const covered = [
    ...coveredChanges.map(({ operation, method, path }) => ({
      operation,
      method: method.toLowerCase(),
      path,
    })),
    ...coveredQuestions.map((question) => ({ ...question, method: "get" })),
  ];
  for (const { operation, method, path } of covered)
    expect(
      operations.find(
        (known) =>
          known.method === method &&
          plain(known.path) === plain(`/api/v1${path}`),
      )?.operationId,
    ).toBe(operation);
});
