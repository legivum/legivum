namespace Legivum.Architecture.Tests.Policy;

public sealed record ArchitectureViolation(string RuleId, string Path, string Message);

public sealed record SourceFile(string Path, string Content)
{
    public static SourceFile CSharp(string path, string content) => new(Normalize(path), content);

    internal static string Normalize(string path) => path.Replace('\\', '/');
}

public static class RuleIds
{
    public const string ProjectDependencyDirection = "backend.project-dependency-direction";
    public const string ProjectDependencyCycle = "backend.project-dependency-cycle";
    public const string ModuleLayout = "backend.module-layout";
    public const string DomainFrameworkDependency = "backend.domain-framework-dependency";
    public const string CrossModuleInternalDependency = "backend.cross-module-internal-dependency";
    public const string CompositionRootInternalDependency = "backend.composition-root-internal-dependency";
    public const string EndpointLayerDependency = "backend.endpoint-layer-dependency";
    public const string ContractModelLeak = "backend.contract-model-leak";
    public const string GlobalUsingBoundaryBypass = "backend.global-using-boundary-bypass";
    public const string GenericCrudAbstraction = "backend.generic-crud-abstraction";
    public const string EntityConfigurationOwnership = "backend.entity-configuration-ownership";
    public const string CrossModuleRelationalBridge = "backend.cross-module-relational-bridge";
    public const string LibraryMembershipMutationBoundary =
        "backend.library-membership-mutation-boundary";
}
