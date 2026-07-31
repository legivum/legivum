import assert from "node:assert/strict";
import test from "node:test";
import path from "node:path";
import { fileURLToPath } from "node:url";

import {
  evaluateFrontendArchitecture,
  evaluateFrontendSources,
  FRONTEND_DEEP_IMPORT_RULE,
  FRONTEND_MODULE_LAYOUT_RULE,
  FRONTEND_SHARED_MODULE_DEPENDENCY_RULE,
} from "../frontendArchitecturePolicy.ts";

const testDirectory = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(testDirectory, "../../..");

void test("repository frontend sources satisfy architecture boundaries", async () => {
  const violations = await evaluateFrontendArchitecture(webRoot);

  assert.deepEqual(violations, []);
});

void test("a feature may import another feature public barrel", () => {
  const violations = evaluateFrontendSources([
    {
      path: "src/modules/libraries/routes/library.tsx",
      content: 'import { EditionLabel } from "../../catalog";\n',
    },
  ]);

  assert.deepEqual(violations, []);
});

void test("a feature cannot deep-import another feature implementation", () => {
  const violations = evaluateFrontendSources([
    {
      path: "src/modules/libraries/routes/library.tsx",
      content:
        'import { EditionCard } from "../../catalog/components/EditionCard";\n',
    },
  ]);

  assert.equal(violations.length, 1);
  assert.equal(violations[0]?.ruleId, FRONTEND_DEEP_IMPORT_RULE);
});

void test("dynamic imports and newly discovered features use the same policy", () => {
  const violations = evaluateFrontendSources([
    {
      path: "src/modules/planning/routes/plan.tsx",
      content:
        'const module = import("../../reading/internal/sessionEditor");\n',
    },
  ]);

  assert.equal(violations.length, 1);
  assert.equal(violations[0]?.ruleId, FRONTEND_DEEP_IMPORT_RULE);
});

void test("comments and strings that resemble imports are not dependencies", () => {
  const violations = evaluateFrontendSources([
    {
      path: "src/modules/catalog/routes/catalog.tsx",
      content: `
        // import "../../libraries/internal/privateRoute";
        const example = "../../libraries/internal/privateRoute";
        export { example };
      `,
    },
  ]);

  assert.deepEqual(violations, []);
});

void test("feature module discovery cannot be bypassed with root casing", () => {
  const violations = evaluateFrontendSources([
    {
      path: "src/Modules/catalog/routes/catalog.tsx",
      content: "export const route = true;\n",
    },
  ]);

  assert.equal(violations.length, 1);
  assert.equal(violations[0]?.ruleId, FRONTEND_MODULE_LAYOUT_RULE);
});

void test("shared source cannot hide a feature dependency", () => {
  const violations = evaluateFrontendSources([
    {
      path: "src/shared/ui/EditionLabel.tsx",
      content: 'export { EditionCard } from "../../modules/catalog";\n',
    },
  ]);

  assert.equal(violations.length, 1);
  assert.equal(violations[0]?.ruleId, FRONTEND_SHARED_MODULE_DEPENDENCY_RULE);
});

void test("application composition can only use a feature barrel", () => {
  const violations = evaluateFrontendSources([
    {
      path: "src/app/router.ts",
      content: 'const route = import("../modules/catalog/routes/catalog");\n',
    },
  ]);

  assert.equal(violations.length, 1);
  assert.equal(violations[0]?.ruleId, FRONTEND_DEEP_IMPORT_RULE);
});
