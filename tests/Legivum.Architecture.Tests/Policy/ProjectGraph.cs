using System.Xml.Linq;

namespace Legivum.Architecture.Tests.Policy;

public sealed record ProjectNode(string Path, IReadOnlyList<string> References);

public sealed class ProjectGraph
{
    private ProjectGraph(IReadOnlyDictionary<string, ProjectNode> projects)
    {
        Projects = projects;
    }

    public IReadOnlyDictionary<string, ProjectNode> Projects { get; }

    public static ProjectGraph Load(string repositoryRoot)
    {
        string sourceRoot = Path.Combine(repositoryRoot, "src");
        var projects = Directory
            .EnumerateFiles(sourceRoot, "*.csproj", SearchOption.AllDirectories)
            .Select(projectPath => LoadProject(repositoryRoot, projectPath))
            .ToDictionary(project => project.Path, StringComparer.Ordinal);
        return new ProjectGraph(projects);
    }

    public static ProjectGraph Create(params (string Path, string[] References)[] projects)
    {
        return new ProjectGraph(projects.ToDictionary(
            project => SourceFile.Normalize(project.Path),
            project => new ProjectNode(
                SourceFile.Normalize(project.Path),
                project.References.Select(SourceFile.Normalize).ToArray()),
            StringComparer.Ordinal));
    }

    private static ProjectNode LoadProject(string repositoryRoot, string projectPath)
    {
        XDocument document = XDocument.Load(projectPath, LoadOptions.None);
        string projectDirectory = Path.GetDirectoryName(projectPath)!;
        string[] references = document
            .Descendants("ProjectReference")
            .Select(element => element.Attribute("Include")?.Value)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => Path.GetFullPath(value!, projectDirectory))
            .Select(value => SourceFile.Normalize(Path.GetRelativePath(repositoryRoot, value)))
            .Order(StringComparer.Ordinal)
            .ToArray();

        return new ProjectNode(
            SourceFile.Normalize(Path.GetRelativePath(repositoryRoot, projectPath)),
            references);
    }
}
