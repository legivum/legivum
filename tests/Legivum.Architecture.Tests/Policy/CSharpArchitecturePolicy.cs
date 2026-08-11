using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Legivum.Architecture.Tests.Policy;

public static class CSharpArchitecturePolicy
{
    private const string CatalogCopyBridgePath =
        "src/Modules/Libraries/Infrastructure/RelationalModelBridgeConfiguration.cs";
    private const string CatalogLibraryEditionBindingType =
        "Legivum.Modules.Catalog.Domain.LibraryEditionBinding";

    private static readonly string[] DomainForbiddenNamespaces =
    [
        "Microsoft.AspNetCore",
        "Microsoft.EntityFrameworkCore",
        "Npgsql",
    ];

    public static IReadOnlyList<ArchitectureViolation> Evaluate(IReadOnlyCollection<SourceFile> sources)
    {
        var violations = new List<ArchitectureViolation>();
        var entityConfigurations = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (SourceFile source in sources.OrderBy(source => source.Path, StringComparer.Ordinal))
        {
            SyntaxTree tree = CSharpSyntaxTree.ParseText(
                source.Content,
                new CSharpParseOptions(LanguageVersion.CSharp14),
                source.Path);
            CompilationUnitSyntax root = tree.GetCompilationUnitRoot();
            ModuleLocation? module = ModuleLocation.FromPath(source.Path);
            string[] referencedNames = ReferencedNames(root).Distinct(StringComparer.Ordinal).ToArray();

            EvaluateGenericCrudDeclarations(source, root, violations);
            if (module is null)
            {
                EvaluateCompositionRootDependencies(source, referencedNames, violations);
                continue;
            }

            EvaluateModuleLayout(source, module, violations);
            EvaluateGlobalUsingBoundaries(source, root, violations);
            EvaluateCrossModuleDependencies(source, module, referencedNames, violations);
            EvaluateLayerDependencies(source, module, referencedNames, violations);
            EvaluateEntityConfigurations(source, module, root, entityConfigurations, violations);
            EvaluateCrossModuleRelationalBridges(source, module, root, violations);
        }

        return violations;
    }

    private static void EvaluateCompositionRootDependencies(
        SourceFile source,
        IEnumerable<string> referencedNames,
        ICollection<ArchitectureViolation> violations)
    {
        bool isHost = source.Path.StartsWith("src/Legivum.Host/", StringComparison.Ordinal);
        bool isManagement = source.Path.StartsWith("src/Legivum.Management/", StringComparison.Ordinal);
        bool isMigrator = source.Path.StartsWith("src/Legivum.Migrator/", StringComparison.Ordinal);
        if (!isHost && !isManagement && !isMigrator)
        {
            return;
        }

        const string prefix = "Legivum.Modules.";
        foreach (string referencedName in referencedNames)
        {
            string normalized = referencedName.Replace("global::", string.Empty, StringComparison.Ordinal);
            int start = normalized.IndexOf(prefix, StringComparison.Ordinal);
            if (start < 0)
            {
                continue;
            }

            string[] parts = normalized[(start + prefix.Length)..].Split('.', StringSplitOptions.RemoveEmptyEntries);
            bool isPublicCompositionSurface = parts.Length == 1 ||
                (isHost && parts.Length == 2 && parts[1] == "Endpoints") ||
                (isManagement && parts.Length == 2 && parts[1] == "Contracts");
            if (!isPublicCompositionSurface)
            {
                AddOnce(
                    violations,
                    new ArchitectureViolation(
                        RuleIds.CompositionRootInternalDependency,
                        source.Path,
                        $"Composition root references a module internal namespace: {referencedName}."));
            }
        }
    }

    private static void EvaluateModuleLayout(
        SourceFile source,
        ModuleLocation module,
        ICollection<ArchitectureViolation> violations)
    {
        string[] allowedLayers = ["Contracts", "Domain", "Features", "Infrastructure", "Endpoints"];
        bool isAllowedRootFile = module.IsRootFile &&
            module.Layer is "ModuleRegistration.cs" or "GlobalUsings.cs";
        if (!isAllowedRootFile && !allowedLayers.Contains(module.Layer, StringComparer.Ordinal))
        {
            AddOnce(
                violations,
                new ArchitectureViolation(
                    RuleIds.ModuleLayout,
                    source.Path,
                    $"Module source must use a D-109 layer folder or an allowed root entry point: {module.Layer}."));
        }
    }

    private static void EvaluateGlobalUsingBoundaries(
        SourceFile source,
        SyntaxNode root,
        ICollection<ArchitectureViolation> violations)
    {
        foreach (UsingDirectiveSyntax usingDirective in root.DescendantNodes().OfType<UsingDirectiveSyntax>())
        {
            if (usingDirective.GlobalKeyword.IsKind(SyntaxKind.None) || usingDirective.Name is null)
            {
                continue;
            }

            string referencedName = usingDirective.Name.ToString().Replace("global::", string.Empty, StringComparison.Ordinal);
            bool canHideLayerDependency = DomainForbiddenNamespaces.Any(prefix => HasNamespacePrefix(referencedName, prefix)) ||
                referencedName.Contains(".Domain", StringComparison.Ordinal) ||
                referencedName.Contains(".Infrastructure", StringComparison.Ordinal);
            if (canHideLayerDependency)
            {
                AddOnce(
                    violations,
                    new ArchitectureViolation(
                        RuleIds.GlobalUsingBoundaryBypass,
                        source.Path,
                        $"Global using can hide a layer dependency and must be explicit in each source file: {referencedName}."));
            }
        }
    }

    private static void EvaluateCrossModuleDependencies(
        SourceFile source,
        ModuleLocation module,
        IEnumerable<string> referencedNames,
        ICollection<ArchitectureViolation> violations)
    {
        const string prefix = "Legivum.Modules.";
        foreach (string referencedName in referencedNames)
        {
            string normalized = referencedName.Replace("global::", string.Empty, StringComparison.Ordinal);
            int start = normalized.IndexOf(prefix, StringComparison.Ordinal);
            if (start < 0)
            {
                continue;
            }

            string[] parts = normalized[(start + prefix.Length)..].Split('.', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || string.Equals(parts[0], module.Name, StringComparison.Ordinal))
            {
                continue;
            }
            if (string.Equals(parts[1], "Contracts", StringComparison.Ordinal))
            {
                continue;
            }

            AddOnce(
                violations,
                new ArchitectureViolation(
                    RuleIds.CrossModuleInternalDependency,
                    source.Path,
                    $"Module {module.Name} references internal namespace of module {parts[0]}: {referencedName}."));
        }
    }

    private static void EvaluateLayerDependencies(
        SourceFile source,
        ModuleLocation module,
        IEnumerable<string> referencedNames,
        ICollection<ArchitectureViolation> violations)
    {
        foreach (string referencedName in referencedNames)
        {
            string normalized = referencedName.Replace("global::", string.Empty, StringComparison.Ordinal);
            if (module.Layer == "Domain" && DomainForbiddenNamespaces.Any(prefix => HasNamespacePrefix(normalized, prefix)))
            {
                AddOnce(
                    violations,
                    new ArchitectureViolation(
                        RuleIds.DomainFrameworkDependency,
                        source.Path,
                        $"Domain source depends on framework or provider namespace: {referencedName}."));
            }

            if (module.Layer == "Endpoints" &&
                (HasNamespacePrefix(normalized, $"Legivum.Modules.{module.Name}.Domain") ||
                 HasNamespacePrefix(normalized, $"Legivum.Modules.{module.Name}.Infrastructure") ||
                 DomainForbiddenNamespaces.Skip(1).Any(prefix => HasNamespacePrefix(normalized, prefix))))
            {
                AddOnce(
                    violations,
                    new ArchitectureViolation(
                        RuleIds.EndpointLayerDependency,
                        source.Path,
                        $"Endpoint source depends on domain, infrastructure, or data-access namespace: {referencedName}."));
            }

            if (module.Layer == "Contracts" &&
                (HasNamespacePrefix(normalized, $"Legivum.Modules.{module.Name}.Domain") ||
                 HasNamespacePrefix(normalized, $"Legivum.Modules.{module.Name}.Infrastructure") ||
                 DomainForbiddenNamespaces.Any(prefix => HasNamespacePrefix(normalized, prefix))))
            {
                AddOnce(
                    violations,
                    new ArchitectureViolation(
                        RuleIds.ContractModelLeak,
                        source.Path,
                        $"Public contract depends on a domain, infrastructure, framework, or provider type: {referencedName}."));
            }
        }
    }

    private static void EvaluateGenericCrudDeclarations(
        SourceFile source,
        SyntaxNode root,
        ICollection<ArchitectureViolation> violations)
    {
        foreach (TypeDeclarationSyntax declaration in root.DescendantNodes().OfType<TypeDeclarationSyntax>())
        {
            bool isGenericRepository = declaration.TypeParameterList is not null &&
                declaration.Identifier.ValueText.EndsWith("Repository", StringComparison.Ordinal);
            bool isCrudService = declaration.Identifier.ValueText.Contains("CrudService", StringComparison.Ordinal);
            if (!isGenericRepository && !isCrudService)
            {
                continue;
            }

            AddOnce(
                violations,
                new ArchitectureViolation(
                    RuleIds.GenericCrudAbstraction,
                    source.Path,
                    $"Generic repository or CRUD service declaration is forbidden: {declaration.Identifier.ValueText}."));
        }
    }

    private static void EvaluateEntityConfigurations(
        SourceFile source,
        ModuleLocation module,
        SyntaxNode root,
        Dictionary<string, string> entityConfigurations,
        ICollection<ArchitectureViolation> violations)
    {
        foreach (TypeDeclarationSyntax declaration in root.DescendantNodes().OfType<TypeDeclarationSyntax>())
        {
            GenericNameSyntax? configuration = declaration.BaseList?
                .Types
                .Select(type => type.Type)
                .SelectMany(type => type.DescendantNodesAndSelf().OfType<GenericNameSyntax>())
                .FirstOrDefault(type => type.Identifier.ValueText == "IEntityTypeConfiguration" && type.TypeArgumentList.Arguments.Count == 1);
            if (configuration is null)
            {
                continue;
            }

            string entity = configuration.TypeArgumentList.Arguments[0].WithoutTrivia().ToString();
            if (module.Layer != "Infrastructure")
            {
                AddOnce(
                    violations,
                    new ArchitectureViolation(
                        RuleIds.EntityConfigurationOwnership,
                        source.Path,
                        $"EF entity configuration for {entity} must live in its module Infrastructure layer."));
            }

            string entityIdentity = entity.Replace("global::", string.Empty, StringComparison.Ordinal).Split('.').Last();
            string ownershipKey = $"{module.Name}:{entityIdentity}";
            if (entityConfigurations.TryGetValue(ownershipKey, out string? existingPath))
            {
                AddOnce(
                    violations,
                    new ArchitectureViolation(
                        RuleIds.EntityConfigurationOwnership,
                        source.Path,
                        $"EF entity {entity} has multiple configurations: {existingPath} and {source.Path}."));
            }
            else
            {
                entityConfigurations.Add(ownershipKey, source.Path);
            }
        }
    }

    private static void EvaluateCrossModuleRelationalBridges(
        SourceFile source,
        ModuleLocation module,
        SyntaxNode root,
        ICollection<ArchitectureViolation> violations)
    {
        foreach (InvocationExpressionSyntax invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            string methodName = string.Empty;
            if (invocation.Expression is MemberAccessExpressionSyntax memberAccess)
            {
                methodName = memberAccess.Name.Identifier.ValueText;
            }
            else if (invocation.Expression is IdentifierNameSyntax identifier)
            {
                methodName = identifier.Identifier.ValueText;
            }

            if (methodName is "HasOne" or "HasMany" or "HasPrincipalKey" or "HasForeignKey" or "Entity")
            {
                foreach (ArgumentSyntax arg in invocation.ArgumentList.Arguments)
                {
                    if (arg.Expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression))
                    {
                        string value = literal.Token.ValueText;
                        if (value.StartsWith("Legivum.Modules.", StringComparison.Ordinal) && !value.StartsWith($"Legivum.Modules.{module.Name}.", StringComparison.Ordinal))
                        {
                            bool isApprovedCatalogCopyBridge =
                                string.Equals(source.Path, CatalogCopyBridgePath, StringComparison.Ordinal) &&
                                string.Equals(value, CatalogLibraryEditionBindingType, StringComparison.Ordinal);
                            if (isApprovedCatalogCopyBridge)
                            {
                                continue;
                            }

                            AddOnce(
                                violations,
                                new ArchitectureViolation(
                                    RuleIds.CrossModuleRelationalBridge,
                                    source.Path,
                                    $"Cross-module relational bridges must be allowlisted in RelationalModelBridgeConfiguration.cs: {value}."));
                        }
                    }
                }
            }
        }
    }

    private static IEnumerable<string> ReferencedNames(CompilationUnitSyntax root)
    {
        foreach (UsingDirectiveSyntax usingDirective in root.DescendantNodes().OfType<UsingDirectiveSyntax>())
        {
            if (usingDirective.Name is not null)
            {
                yield return usingDirective.Name.ToString();
            }
        }

        foreach (QualifiedNameSyntax name in root.DescendantNodes().OfType<QualifiedNameSyntax>())
        {
            yield return name.ToString();
        }

        foreach (AliasQualifiedNameSyntax name in root.DescendantNodes().OfType<AliasQualifiedNameSyntax>())
        {
            yield return name.ToString();
        }

        foreach (MemberAccessExpressionSyntax memberAccess in root.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
        {
            yield return memberAccess.ToString();
        }
    }

    private static bool HasNamespacePrefix(string value, string prefix)
    {
        return value.Equals(prefix, StringComparison.Ordinal) ||
            value.StartsWith($"{prefix}.", StringComparison.Ordinal);
    }

    private static void AddOnce(ICollection<ArchitectureViolation> violations, ArchitectureViolation violation)
    {
        if (!violations.Any(existing =>
                existing.RuleId == violation.RuleId &&
                existing.Path == violation.Path &&
                existing.Message == violation.Message))
        {
            violations.Add(violation);
        }
    }

    private sealed record ModuleLocation(string Name, string Layer, bool IsRootFile)
    {
        public static ModuleLocation? FromPath(string path)
        {
            string[] parts = SourceFile.Normalize(path).Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4 || parts[0] != "src" || parts[1] != "Modules")
            {
                return null;
            }

            return new ModuleLocation(parts[2], parts[3], parts.Length == 4);
        }
    }
}
