namespace Legivum.Architecture.Tests.Policy;

public static class ArchitecturePolicy
{
    public static IReadOnlyList<ArchitectureViolation> Evaluate(string repositoryRoot)
    {
        ProjectGraph graph = ProjectGraph.Load(repositoryRoot);
        var sourceFiles = Directory
            .EnumerateFiles(Path.Combine(repositoryRoot, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsGeneratedOutput(path))
            .Select(path => SourceFile.CSharp(
                Path.GetRelativePath(repositoryRoot, path),
                File.ReadAllText(path)))
            .ToArray();

        return ProjectGraphPolicy
            .Evaluate(graph)
            .Concat(CSharpArchitecturePolicy.Evaluate(sourceFiles))
            .OrderBy(violation => violation.RuleId, StringComparer.Ordinal)
            .ThenBy(violation => violation.Path, StringComparer.Ordinal)
            .ThenBy(violation => violation.Message, StringComparer.Ordinal)
            .ToArray();
    }

    private static bool IsGeneratedOutput(string path)
    {
        string normalized = SourceFile.Normalize(path);
        return normalized.Contains("/bin/", StringComparison.Ordinal) ||
            normalized.Contains("/obj/", StringComparison.Ordinal);
    }
}
