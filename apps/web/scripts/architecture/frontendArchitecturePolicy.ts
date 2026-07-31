import { readFile, readdir } from "node:fs/promises";
import path from "node:path";

import ts from "typescript";

export const FRONTEND_DEEP_IMPORT_RULE = "frontend.cross-module-deep-import";
export const FRONTEND_MODULE_LAYOUT_RULE = "frontend.module-layout";
export const FRONTEND_SHARED_MODULE_DEPENDENCY_RULE =
  "frontend.shared-module-dependency";

export interface FrontendSourceFile {
  readonly path: string;
  readonly content: string;
}

export interface FrontendArchitectureViolation {
  readonly ruleId: string;
  readonly path: string;
  readonly message: string;
}

interface ModuleLocation {
  readonly name: string;
  readonly remainder: readonly string[];
}

export async function evaluateFrontendArchitecture(
  webRoot: string,
): Promise<readonly FrontendArchitectureViolation[]> {
  const sourceRoot = path.join(webRoot, "src");
  const sourcePaths = await collectSourcePaths(sourceRoot);
  const sourceFiles = await Promise.all(
    sourcePaths.map(async (sourcePath): Promise<FrontendSourceFile> => ({
      path: toPosix(path.relative(webRoot, sourcePath)),
      content: await readFile(sourcePath, "utf8"),
    })),
  );
  return evaluateFrontendSources(sourceFiles);
}

export function evaluateFrontendSources(
  sourceFiles: readonly FrontendSourceFile[],
): readonly FrontendArchitectureViolation[] {
  const violations: FrontendArchitectureViolation[] = [];
  for (const source of [...sourceFiles].sort((left, right) =>
    left.path.localeCompare(right.path, "en"),
  )) {
    const sourcePath = toPosix(source.path);
    const sourceParts = sourcePath.split("/").filter(Boolean);
    if (
      sourceParts[0] === "src" &&
      sourceParts[1]?.toLowerCase() === "modules" &&
      sourceParts[1] !== "modules"
    ) {
      violations.push({
        ruleId: FRONTEND_MODULE_LAYOUT_RULE,
        path: sourcePath,
        message:
          "Frontend feature root must be named src/modules with exact casing.",
      });
      continue;
    }
    const scriptKind = sourcePath.endsWith(".tsx")
      ? ts.ScriptKind.TSX
      : ts.ScriptKind.TS;
    const tree = ts.createSourceFile(
      sourcePath,
      source.content,
      ts.ScriptTarget.Latest,
      true,
      scriptKind,
    );

    const sourceModule = moduleLocation(sourcePath);
    for (const specifier of importSpecifiers(tree)) {
      const targetPath = resolveImport(sourcePath, specifier);
      const targetModule = moduleLocation(targetPath);
      if (sourcePath.startsWith("src/shared/") && targetModule !== null) {
        violations.push({
          ruleId: FRONTEND_SHARED_MODULE_DEPENDENCY_RULE,
          path: sourcePath,
          message: `Shared source cannot depend on feature module ${targetModule.name}: ${specifier}.`,
        });
        continue;
      }
      const isCompositionSource =
        sourcePath.startsWith("src/app/") ||
        sourcePath.startsWith("src/offline/");
      if (
        isCompositionSource &&
        targetModule !== null &&
        !isPublicBarrel(targetModule.remainder)
      ) {
        violations.push({
          ruleId: FRONTEND_DEEP_IMPORT_RULE,
          path: sourcePath,
          message: `Composition source deep-imports feature ${targetModule.name}: ${specifier}.`,
        });
        continue;
      }
      if (
        sourceModule === null ||
        targetModule === null ||
        targetModule.name === sourceModule.name ||
        isPublicBarrel(targetModule.remainder)
      ) {
        continue;
      }

      violations.push({
        ruleId: FRONTEND_DEEP_IMPORT_RULE,
        path: sourcePath,
        message: `Feature ${sourceModule.name} deep-imports ${targetModule.name}: ${specifier}.`,
      });
    }
  }
  return violations;
}

async function collectSourcePaths(
  directory: string,
): Promise<readonly string[]> {
  const entries = await readdir(directory, { withFileTypes: true });
  const paths: string[] = [];
  for (const entry of entries.sort((left, right) =>
    left.name.localeCompare(right.name, "en"),
  )) {
    const entryPath = path.join(directory, entry.name);
    if (entry.isDirectory()) {
      paths.push(...(await collectSourcePaths(entryPath)));
    } else if (entry.isFile() && /\.(?:ts|tsx)$/.test(entry.name)) {
      paths.push(entryPath);
    }
  }
  return paths;
}

function* importSpecifiers(tree: ts.SourceFile): Generator<string> {
  function* visit(node: ts.Node): Generator<string> {
    if (
      (ts.isImportDeclaration(node) || ts.isExportDeclaration(node)) &&
      node.moduleSpecifier !== undefined &&
      ts.isStringLiteralLike(node.moduleSpecifier)
    ) {
      yield node.moduleSpecifier.text;
    }
    if (
      ts.isCallExpression(node) &&
      node.expression.kind === ts.SyntaxKind.ImportKeyword &&
      node.arguments.length === 1 &&
      ts.isStringLiteralLike(node.arguments[0])
    ) {
      yield node.arguments[0].text;
    }
    for (const child of node.getChildren(tree)) {
      yield* visit(child);
    }
  }

  yield* visit(tree);
}

function resolveImport(sourcePath: string, specifier: string): string {
  if (specifier.startsWith(".")) {
    return toPosix(
      path.posix.normalize(
        path.posix.join(path.posix.dirname(sourcePath), specifier),
      ),
    );
  }
  if (specifier.startsWith("@/") || specifier.startsWith("~/")) {
    return `src/${specifier.slice(2)}`;
  }
  if (specifier.startsWith("/src/")) {
    return specifier.slice(1);
  }
  return toPosix(specifier);
}

function moduleLocation(sourcePath: string): ModuleLocation | null {
  const parts = toPosix(sourcePath).split("/").filter(Boolean);
  const modulesIndex = parts.findIndex(
    (part, index) => part === "modules" && parts[index - 1] === "src",
  );
  if (modulesIndex < 0 || modulesIndex + 1 >= parts.length) {
    return null;
  }
  const moduleName = parts[modulesIndex + 1];
  return {
    name: moduleName,
    remainder: parts.slice(modulesIndex + 2),
  };
}

function isPublicBarrel(remainder: readonly string[]): boolean {
  if (remainder.length === 0) {
    return true;
  }
  return (
    remainder.length === 1 && /^index(?:\.[cm]?[jt]sx?)?$/.test(remainder[0])
  );
}

function toPosix(value: string): string {
  return value.replaceAll(path.sep, "/");
}
