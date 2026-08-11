using Legivum.Architecture.Tests.Policy;

namespace Legivum.Architecture.Tests;

public sealed class ProjectGraphPolicyTests
{
    [Fact]
    public void ProjectGraph_WhenModuleReferencesBuildingBlocks_AllowsDependency()
    {
        ProjectGraph graph = ProjectGraph.Create(
            ("src/BuildingBlocks/Legivum.BuildingBlocks.csproj", Array.Empty<string>()),
            ("src/Modules/Catalog/Legivum.Modules.Catalog.csproj", ["src/BuildingBlocks/Legivum.BuildingBlocks.csproj"]));

        IReadOnlyList<ArchitectureViolation> violations = ProjectGraphPolicy.Evaluate(graph);

        Assert.Empty(violations);
    }

    [Fact]
    public void ProjectGraph_WhenLibrariesReferencesCatalog_AllowsDependency()
    {
        ProjectGraph graph = ProjectGraph.Create(
            ("src/BuildingBlocks/Legivum.BuildingBlocks.csproj", Array.Empty<string>()),
            ("src/Modules/Catalog/Legivum.Modules.Catalog.csproj", ["src/BuildingBlocks/Legivum.BuildingBlocks.csproj"]),
            ("src/Modules/Libraries/Legivum.Modules.Libraries.csproj",
            [
                "src/BuildingBlocks/Legivum.BuildingBlocks.csproj",
                "src/Modules/Catalog/Legivum.Modules.Catalog.csproj",
            ]));

        IReadOnlyList<ArchitectureViolation> violations = ProjectGraphPolicy.Evaluate(graph);

        Assert.Empty(violations);
    }

    [Fact]
    public void ProjectGraph_WhenManagementReferencesModule_AllowsDependency()
    {
        ProjectGraph graph = ProjectGraph.Create(
            ("src/BuildingBlocks/Legivum.BuildingBlocks.csproj", Array.Empty<string>()),
            ("src/Modules/IdentityAccess/Legivum.Modules.IdentityAccess.csproj", ["src/BuildingBlocks/Legivum.BuildingBlocks.csproj"]),
            ("src/Legivum.Management/Legivum.Management.csproj",
            [
                "src/BuildingBlocks/Legivum.BuildingBlocks.csproj",
                "src/Modules/IdentityAccess/Legivum.Modules.IdentityAccess.csproj",
            ]));

        IReadOnlyList<ArchitectureViolation> violations = ProjectGraphPolicy.Evaluate(graph);

        Assert.Empty(violations);
    }

    [Fact]
    public void ProjectGraph_WhenBuildingBlocksReferencesModule_ReportsDependencyDirection()
    {
        ProjectGraph graph = ProjectGraph.Create(
            ("src/BuildingBlocks/Legivum.BuildingBlocks.csproj", ["src/Modules/Catalog/Legivum.Modules.Catalog.csproj"]),
            ("src/Modules/Catalog/Legivum.Modules.Catalog.csproj", Array.Empty<string>()));

        IReadOnlyList<ArchitectureViolation> violations = ProjectGraphPolicy.Evaluate(graph);

        Assert.Contains(violations, violation => violation.RuleId == RuleIds.ProjectDependencyDirection);
    }

    [Fact]
    public void ProjectGraph_WhenProductionProjectsFormCycle_ReportsCycle()
    {
        ProjectGraph graph = ProjectGraph.Create(
            ("src/Modules/Catalog/Legivum.Modules.Catalog.csproj", ["src/Modules/Libraries/Legivum.Modules.Libraries.csproj"]),
            ("src/Modules/Libraries/Legivum.Modules.Libraries.csproj", ["src/Modules/Catalog/Legivum.Modules.Catalog.csproj"]));

        IReadOnlyList<ArchitectureViolation> violations = ProjectGraphPolicy.Evaluate(graph);

        Assert.Contains(violations, violation => violation.RuleId == RuleIds.ProjectDependencyCycle);
    }
}
