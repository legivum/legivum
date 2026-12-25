import { isDeepStrictEqual } from "node:util";

export const RELEASE_WORKFLOW_PATH = ".github/workflows/release.yml";

const CHECKOUT_STEP = {
  uses: "actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1",
  with: { "persist-credentials": false },
};

// Release is the one workflow that may write packages and releases and that
// sees the Android signing key, so its whole content is agreed here rather
// than a list of rules it has to meet. Only a pushed version tag starts it: no
// pull request, schedule or button does.
const EXPECTED_RELEASE_WORKFLOW = Object.freeze({
  name: "release",
  on: {
    push: {
      tags: ["v[0-9]+.[0-9]+.[0-9]+", "v[0-9]+.[0-9]+.[0-9]+-rc.[0-9]+"],
    },
  },
  permissions: { contents: "read" },
  concurrency: {
    group: "release-${{ github.ref }}",
    "cancel-in-progress": false,
  },
  env: { IMAGE: "ghcr.io/${{ github.repository }}" },
  jobs: {
    image: {
      name: "image (${{ matrix.arch }})",
      permissions: { contents: "read", packages: "write" },
      strategy: {
        matrix: {
          include: [
            { arch: "amd64", runner: "ubuntu-latest" },
            { arch: "arm64", runner: "ubuntu-24.04-arm" },
          ],
        },
      },
      "runs-on": "${{ matrix.runner }}",
      "timeout-minutes": 45,
      steps: [
        CHECKOUT_STEP,
        {
          name: "Build, install and publish the image",
          env: {
            ARCH: "${{ matrix.arch }}",
            GH_TOKEN: "${{ github.token }}",
          },
          run: "./scripts/release/image.sh",
        },
      ],
    },
    android: {
      name: "android",
      permissions: { contents: "read" },
      environment: "release",
      "runs-on": "ubuntu-latest",
      "timeout-minutes": 30,
      steps: [
        CHECKOUT_STEP,
        {
          uses: "actions/setup-node@820762786026740c76f36085b0efc47a31fe5020",
          with: {
            "node-version-file": ".node-version",
            "package-manager-cache": false,
          },
        },
        {
          name: "Build and sign the app",
          env: {
            ANDROID_KEYSTORE_BASE64: "${{ secrets.ANDROID_KEYSTORE_BASE64 }}",
            ANDROID_KEYSTORE_PASSWORD:
              "${{ secrets.ANDROID_KEYSTORE_PASSWORD }}",
          },
          run: "./scripts/release/android.sh artifacts/release",
        },
        {
          uses: "actions/upload-artifact@cf430e030ddbb5b0abf93d22962f4752f3646cd9",
          with: {
            name: "android",
            path: "artifacts/release",
            "if-no-files-found": "error",
          },
        },
      ],
    },
    draft: {
      name: "draft",
      needs: ["image", "android"],
      permissions: { contents: "write", packages: "write" },
      "runs-on": "ubuntu-latest",
      "timeout-minutes": 10,
      steps: [
        CHECKOUT_STEP,
        {
          uses: "actions/download-artifact@9000827ccba6bdab643e8b6fd33ac0654aef8333",
          with: { name: "android", path: "artifacts/release" },
        },
        {
          name: "Join the images and prepare the release",
          env: { GH_TOKEN: "${{ github.token }}" },
          run: "./scripts/release/draft.sh artifacts/release",
        },
      ],
    },
  },
});

export function evaluateReleaseWorkflow(workflow) {
  const violations = isDeepStrictEqual(workflow, EXPECTED_RELEASE_WORKFLOW)
    ? []
    : ["release.yml must match its exact contract"];
  return { ok: violations.length === 0, violations };
}
