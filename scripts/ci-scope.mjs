// Decides whether a pull request can affect the server. Only the slow
// integration and deployment gates depend on the answer; every other gate
// always runs. Anything not listed here counts as a server change, so a new
// kind of file runs everything until someone decides otherwise.
const WEB_ONLY_PREFIXES = Object.freeze([
  "apps/web/android/",
  "apps/web/brand/",
  "apps/web/e2e/",
  "apps/web/public/",
  "apps/web/scripts/",
  "apps/web/src/",
  "docs/",
]);

// Generated from the server's HTTP contract.
const SERVER_PREFIXES = Object.freeze(["apps/web/src/shared/api/generated/"]);

export function isServerPath(file) {
  return (
    SERVER_PREFIXES.some((prefix) => file.startsWith(prefix)) ||
    !WEB_ONLY_PREFIXES.some((prefix) => file.startsWith(prefix))
  );
}

// `diff` lists the paths a pull request changes, or null when unknown.
export function affectsServer({ eventName, diff }) {
  if (eventName !== "pull_request" || diff === null || diff.length === 0) {
    return true;
  }
  return diff.some(isServerPath);
}

// GitHub checks a pull request out as a merge commit whose first parent is the
// target branch, so comparing the two gives exactly what the merge changes.
// Renames are split so that moving a file out of the server is still seen.
export async function readPullRequestDiff(git) {
  const parents = await git(["rev-list", "--parents", "--max-count=1", "HEAD"]);
  if (parents.code !== 0 || parents.output.trim().split(/\s+/).length !== 3) {
    return null;
  }
  const changed = await git([
    "diff",
    "--name-only",
    "--no-renames",
    "-z",
    "HEAD^1",
    "HEAD",
  ]);
  return changed.code === 0 ? changed.output.split("\0").filter(Boolean) : null;
}
