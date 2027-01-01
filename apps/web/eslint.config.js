import eslint from "@eslint/js";
import reactHooks from "eslint-plugin-react-hooks";
import reactRefresh from "eslint-plugin-react-refresh";
import globals from "globals";
import typescriptEslint from "typescript-eslint";

export default typescriptEslint.config(
  {
    ignores: [
      ".vitest-attachments",
      "android",
      "coverage",
      "dist",
      "eslint.config.js",
      "playwright-report",
      "src/shared/api/generated",
      "src/test/public",
      "storybook-static",
      "test-results",
    ],
  },
  eslint.configs.recommended,
  ...typescriptEslint.configs.strictTypeChecked,
  ...typescriptEslint.configs.stylisticTypeChecked,
  reactHooks.configs.flat.recommended,
  {
    files: ["**/*.{ts,tsx}"],
    languageOptions: {
      globals: globals.browser,
      parserOptions: {
        projectService: true,
        tsconfigRootDir: import.meta.dirname,
      },
    },
    plugins: {
      "react-refresh": reactRefresh,
    },
    rules: {
      "@typescript-eslint/consistent-type-imports": [
        "error",
        { fixStyle: "inline-type-imports" },
      ],
      "react-refresh/only-export-components": [
        "warn",
        { allowConstantExport: true },
      ],
    },
  },
  {
    // Missing on a home network without encryption, where Legivum runs as well.
    files: ["src/**/*.{ts,tsx}"],
    ignores: ["**/*.test.{ts,tsx}", "src/test/**"],
    rules: {
      "no-restricted-properties": [
        "error",
        {
          object: "crypto",
          property: "randomUUID",
          message: "Use createRandomId from shared/platform/randomId.",
        },
        {
          object: "crypto",
          property: "subtle",
          message: "Use sha256Hex from shared/platform/sha256.",
        },
        {
          object: "navigator",
          property: "clipboard",
          message: "Use copyText from shared/platform/copyText.",
        },
        {
          object: "AbortSignal",
          property: "any",
          message: "Use anySignal from shared/platform/anySignal.",
        },
      ],
    },
  },
);
