using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Legivum.Architecture.Tests.Policy;

public static class CSharpArchitecturePolicy
{
    private const string CatalogCopyBridgePath =
        "src/Modules/Libraries/Infrastructure/RelationalModelBridgeConfiguration.cs";
    private const string LibrarySyncMutationWriterPath =
        "src/Modules/Libraries/Features/Sync/LibrarySyncMutationWriter.cs";
    private static readonly BridgeRelationship[] ApprovedRelationalBridges =
    [
        new("Legivum.Modules.Catalog.Domain.Work", "Legivum.Modules.Libraries.Domain.Library", ["OwnerLibraryId"], [], "fk_works_libraries_owner_library_id"),
        new("Legivum.Modules.Catalog.Domain.Contributor", "Legivum.Modules.Libraries.Domain.Library", ["OwnerLibraryId"], [], "fk_contributors_libraries_owner_library_id"),
        new("Legivum.Modules.Catalog.Domain.Edition", "Legivum.Modules.Libraries.Domain.Library", ["OwnerLibraryId"], [], "fk_editions_libraries_owner_library_id"),
        new("Legivum.Modules.Catalog.Domain.LibraryEditionBinding", "Legivum.Modules.Libraries.Domain.Library", ["LibraryId"], [], "fk_library_editions_libraries_library_id"),
        new("Legivum.Modules.Libraries.Domain.Copy", "Legivum.Modules.IdentityAccess.Domain.Account", ["CreatedByAccountId"], [], "fk_copies_accounts_created_by_account_id"),
        new("Legivum.Modules.Libraries.Domain.Copy", "Legivum.Modules.IdentityAccess.Domain.Account", ["ArchivedByAccountId"], [], "fk_copies_accounts_archived_by_account_id"),
        new("Legivum.Modules.Libraries.Domain.Location", "Legivum.Modules.IdentityAccess.Domain.Account", ["CreatedByAccountId"], [], "fk_locations_accounts_created_by_account_id"),
        new("Legivum.Modules.Libraries.Domain.CopyLocationHistory", "Legivum.Modules.IdentityAccess.Domain.Account", ["MovedByAccountId"], [], "fk_copy_location_history_accounts_moved_by_account_id"),
        new("Legivum.Modules.Libraries.Domain.LibraryInvitation", "Legivum.Modules.IdentityAccess.Domain.Account", ["IssuerAccountId"], [], "fk_library_invitations_accounts_issuer_account_id"),
        new("Legivum.Modules.Libraries.Domain.Copy", "Legivum.Modules.Catalog.Domain.LibraryEditionBinding", ["CatalogEntryId", "LibraryId"], ["Id", "LibraryId"], "fk_copies_library_editions_catalog_entry_library"),
        new("Legivum.Modules.Libraries.Domain.Copy", "Legivum.Modules.Catalog.Domain.LibraryEditionBinding", ["CatalogEntryId", "LibraryId", "CatalogFormat"], ["Id", "LibraryId", "EditionFormat"], "fk_copies_library_editions_catalog_entry_library_format"),
    ];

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
            EvaluateLibraryMembershipMutationBoundary(source, root, violations);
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

    private static void EvaluateLibraryMembershipMutationBoundary(
        SourceFile source,
        CompilationUnitSyntax root,
        ICollection<ArchitectureViolation> violations)
    {
        if (string.Equals(source.Path, LibrarySyncMutationWriterPath, StringComparison.Ordinal))
        {
            return;
        }

        var identifiersByScope = new Dictionary<SyntaxNode, HashSet<string>>();
        foreach (InvocationExpressionSyntax invocation in
            root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            HashSet<string> membershipIdentifiers = MembershipIdentifiersInScope(
                invocation,
                root,
                identifiersByScope);
            string method = GetInvokedMethodName(invocation);
            bool violates = method switch
            {
                "CreateOwner" or "CreateInvited" =>
                    IsLibraryMembershipReceiver(invocation.Expression),
                "ChangeRole" or "AssignSyncVersion" =>
                    IsMembershipInstanceReceiver(invocation.Expression, membershipIdentifiers),
                "Add" or "AddAsync" or "AddRange" or "AddRangeAsync" or
                "Update" or "UpdateRange" or "Remove" or "RemoveRange" =>
                    invocation.ArgumentList.Arguments.Any(argument =>
                        TargetsMembership(argument.Expression, membershipIdentifiers)),
                "ExecuteUpdate" or "ExecuteUpdateAsync" or
                "ExecuteDelete" or "ExecuteDeleteAsync" =>
                    InvocationChainTargetsMembership(invocation, membershipIdentifiers) ||
                    invocation.ArgumentList.Arguments.Any(argument =>
                        TargetsMembership(argument.Expression, membershipIdentifiers)),
                _ => false,
            };

            if (violates)
            {
                AddLibraryMembershipMutationViolation(source, method, violations);
            }
        }

        foreach (AssignmentExpressionSyntax assignment in root.DescendantNodes()
            .OfType<AssignmentExpressionSyntax>())
        {
            HashSet<string> membershipIdentifiers = MembershipIdentifiersInScope(
                assignment,
                root,
                identifiersByScope);
            if (assignment.Left is MemberAccessExpressionSyntax
                {
                    Name.Identifier.ValueText: "State",
                    Expression: InvocationExpressionSyntax entryInvocation,
                } &&
                string.Equals(GetInvokedMethodName(entryInvocation), "Entry", StringComparison.Ordinal) &&
                entryInvocation.ArgumentList.Arguments.Any(argument =>
                    TargetsMembership(argument.Expression, membershipIdentifiers)))
            {
                AddLibraryMembershipMutationViolation(source, "Entry.State", violations);
            }
        }

        if (ContainsLibraryMembershipDml(root))
        {
            AddLibraryMembershipMutationViolation(source, "raw membership DML", violations);
        }
    }

    private static HashSet<string> MembershipIdentifiersInScope(
        SyntaxNode target,
        CompilationUnitSyntax root,
        Dictionary<SyntaxNode, HashSet<string>> identifiersByScope)
    {
        SyntaxNode scope = target.AncestorsAndSelf().FirstOrDefault(node =>
            node is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or
                AccessorDeclarationSyntax) ?? root;
        if (identifiersByScope.TryGetValue(scope, out HashSet<string>? cached))
        {
            return cached;
        }

        var identifiers = scope.DescendantNodes()
            .OfType<VariableDeclarationSyntax>()
            .Where(declaration => IsLibraryMembershipType(declaration.Type))
            .SelectMany(declaration => declaration.Variables)
            .Select(variable => variable.Identifier.ValueText)
            .Concat(scope.DescendantNodes()
                .OfType<ParameterSyntax>()
                .Where(parameter => parameter.Type is not null &&
                    IsLibraryMembershipType(parameter.Type))
                .Select(parameter => parameter.Identifier.ValueText))
            .Concat(root.DescendantNodes()
                .OfType<FieldDeclarationSyntax>()
                .Where(field => IsLibraryMembershipType(field.Declaration.Type))
                .SelectMany(field => field.Declaration.Variables)
                .Select(variable => variable.Identifier.ValueText))
            .Concat(root.DescendantNodes()
                .OfType<PropertyDeclarationSyntax>()
                .Where(property => IsLibraryMembershipType(property.Type))
                .Select(property => property.Identifier.ValueText))
            .ToHashSet(StringComparer.Ordinal);

        bool changed;
        do
        {
            changed = false;
            foreach (VariableDeclaratorSyntax variable in scope.DescendantNodes()
                .OfType<VariableDeclaratorSyntax>())
            {
                if (variable.Initializer is not null &&
                    TargetsMembership(variable.Initializer.Value, identifiers))
                {
                    changed |= identifiers.Add(variable.Identifier.ValueText);
                }
            }

            foreach (AssignmentExpressionSyntax assignment in scope.DescendantNodes()
                .OfType<AssignmentExpressionSyntax>())
            {
                if (assignment.Left is IdentifierNameSyntax left &&
                    TargetsMembership(assignment.Right, identifiers))
                {
                    changed |= identifiers.Add(left.Identifier.ValueText);
                }
            }
        }
        while (changed);

        identifiersByScope.Add(scope, identifiers);
        return identifiers;
    }

    private static bool IsLibraryMembershipType(TypeSyntax type) =>
        type.DescendantNodesAndSelf()
            .OfType<SimpleNameSyntax>()
            .Any(name => string.Equals(
                name.Identifier.ValueText,
                "LibraryMembership",
                StringComparison.Ordinal));

    private static bool ExplicitlyTargetsMembership(ExpressionSyntax? expression) =>
        expression is not null &&
        expression.DescendantNodesAndSelf()
            .OfType<SimpleNameSyntax>()
            .Any(name => string.Equals(
                name.Identifier.ValueText,
                "LibraryMembership",
                StringComparison.Ordinal));

    private static bool IsLibraryMembershipReceiver(ExpressionSyntax expression) =>
        expression is MemberAccessExpressionSyntax member &&
        member.Expression.ToString().EndsWith("LibraryMembership", StringComparison.Ordinal);

    private static bool IsMembershipInstanceReceiver(
        ExpressionSyntax expression,
        HashSet<string> membershipIdentifiers) =>
        expression is MemberAccessExpressionSyntax member &&
        member.Expression is IdentifierNameSyntax identifier &&
        membershipIdentifiers.Contains(identifier.Identifier.ValueText);

    private static bool TargetsMembership(
        ExpressionSyntax expression,
        HashSet<string> membershipIdentifiers) =>
        expression switch
        {
            IdentifierNameSyntax identifier =>
                membershipIdentifiers.Contains(identifier.Identifier.ValueText),
            ObjectCreationExpressionSyntax creation when creation.Type is not null =>
                IsLibraryMembershipType(creation.Type),
            InvocationExpressionSyntax invocation =>
                IsLibraryMembershipReceiver(invocation.Expression) ||
                InvocationChainTargetsMembership(invocation, membershipIdentifiers),
            _ => ExplicitlyTargetsMembership(expression),
        };

    private static bool InvocationChainTargetsMembership(
        InvocationExpressionSyntax invocation,
        HashSet<string> membershipIdentifiers)
    {
        string expression = invocation.Expression.ToString();
        if (ExplicitlyTargetsMembership(invocation.Expression))
        {
            return true;
        }

        return membershipIdentifiers.Any(identifier =>
            expression.StartsWith(identifier + ".", StringComparison.Ordinal));
    }

    private static bool ContainsLibraryMembershipDml(CompilationUnitSyntax root)
    {
        string literalText = string.Join(
            ' ',
            root.DescendantTokens()
                .Where(token =>
                    token.IsKind(SyntaxKind.StringLiteralToken) ||
                    token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                .Select(token => token.ValueText));
        bool referencesMembershipTable = literalText.Contains(
            "libraries.library_memberships",
            StringComparison.OrdinalIgnoreCase);
        bool containsDml = System.Text.RegularExpressions.Regex.IsMatch(
            literalText,
            @"\b(?:INSERT\s+INTO|DELETE\s+FROM)\b|(?<!\bFOR\s)\bUPDATE\b",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase |
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        return referencesMembershipTable && containsDml;
    }

    private static void AddLibraryMembershipMutationViolation(
        SourceFile source,
        string mutation,
        ICollection<ArchitectureViolation> violations) =>
        AddOnce(
            violations,
            new ArchitectureViolation(
                RuleIds.LibraryMembershipMutationBoundary,
                source.Path,
                $"Library membership mutation must use LibrarySyncMutationWriter: {mutation}."));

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
        var approvedStatements = new HashSet<ExpressionStatementSyntax>();
        var matchedRelationships = new List<BridgeRelationship>();
        bool isExactBridgePath = string.Equals(source.Path, CatalogCopyBridgePath, StringComparison.Ordinal);
        foreach (InvocationExpressionSyntax invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (GetInvokedMethodName(invocation) is not ("Entity" or "HasOne"))
            {
                continue;
            }
            ArgumentSyntax? firstArgument = invocation.ArgumentList.Arguments.FirstOrDefault();
            if (firstArgument is null || firstArgument.Expression is LiteralExpressionSyntax or LambdaExpressionSyntax)
            {
                continue;
            }
            if (invocation.Expression is MemberAccessExpressionSyntax member && member.Name is GenericNameSyntax)
            {
                continue;
            }

            AddOnce(
                violations,
                new ArchitectureViolation(
                    RuleIds.CrossModuleRelationalBridge,
                    source.Path,
                    "String-metadata Entity/HasOne targets must use direct string literals."));
        }
        foreach (ExpressionStatementSyntax statement in root.DescendantNodes().OfType<ExpressionStatementSyntax>())
        {
            string[] crossModuleTypes = statement.DescendantNodes()
                .OfType<LiteralExpressionSyntax>()
                .Where(literal => literal.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(literal => literal.Token.ValueText)
                .Where(value => value.StartsWith("Legivum.Modules.", StringComparison.Ordinal) &&
                    !value.StartsWith($"Legivum.Modules.{module.Name}.", StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (crossModuleTypes.Length == 0)
            {
                continue;
            }

            BridgeRelationship? relationship = null;
            bool approved = string.Equals(source.Path, CatalogCopyBridgePath, StringComparison.Ordinal) &&
                TryReadBridgeRelationship(statement, out relationship) &&
                ApprovedRelationalBridges.Any(candidate => BridgeRelationshipsEqual(candidate, relationship));
            if (approved)
            {
                approvedStatements.Add(statement);
                matchedRelationships.Add(relationship!);
            }
            else
            {
                AddOnce(
                    violations,
                    new ArchitectureViolation(
                        RuleIds.CrossModuleRelationalBridge,
                        source.Path,
                        $"Cross-module relational bridge is not an exact approved relationship: {string.Join(", ", crossModuleTypes)}."));
            }
        }

        foreach (LiteralExpressionSyntax literal in root.DescendantNodes().OfType<LiteralExpressionSyntax>())
        {
            if (!literal.IsKind(SyntaxKind.StringLiteralExpression))
            {
                continue;
            }

            string value = literal.Token.ValueText;
            if (!value.StartsWith("Legivum.Modules.", StringComparison.Ordinal) ||
                value.StartsWith($"Legivum.Modules.{module.Name}.", StringComparison.Ordinal))
            {
                continue;
            }

            ExpressionStatementSyntax? containingStatement = literal.Ancestors().OfType<ExpressionStatementSyntax>().FirstOrDefault();
            bool isRelationalArgument = literal.Ancestors()
                .OfType<InvocationExpressionSyntax>()
                .Any(invocation => GetInvokedMethodName(invocation) is
                    "Entity" or "HasOne" or "HasMany" or "HasForeignKey" or "HasPrincipalKey");
            bool isOutsideApprovedRelationship = isExactBridgePath
                ? containingStatement is null || !approvedStatements.Contains(containingStatement)
                : isRelationalArgument;
            if (isOutsideApprovedRelationship)
            {
                AddOnce(
                    violations,
                    new ArchitectureViolation(
                        RuleIds.CrossModuleRelationalBridge,
                        source.Path,
                        $"Cross-module relational type literal is outside an exact approved relationship: {value}."));
            }
        }


        if (isExactBridgePath)
        {
            bool exactRelationshipSet = matchedRelationships.Count == ApprovedRelationalBridges.Length &&
                ApprovedRelationalBridges.All(expected =>
                    matchedRelationships.Count(actual => BridgeRelationshipsEqual(expected, actual)) == 1);
            MethodDeclarationSyntax[] methods = root.DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
            bool exactMethod = methods.Length == 1 &&
                methods[0].Identifier.ValueText == "Configure" &&
                methods[0].ParameterList.Parameters.Count == 1 &&
                methods[0].ParameterList.Parameters[0].Identifier.ValueText == "modelBuilder";
            bool unsupportedSyntax = root.DescendantNodes().Any(node => node is
                LocalDeclarationStatementSyntax or
                InterpolatedStringExpressionSyntax or
                LocalFunctionStatementSyntax) ||
                root.DescendantNodes().OfType<BinaryExpressionSyntax>()
                    .Any(binary => binary.IsKind(SyntaxKind.AddExpression));
            bool exactStatements = root.DescendantNodes().OfType<ExpressionStatementSyntax>().All(statement =>
                approvedStatements.Contains(statement) || IsExactNullGuard(statement));
            if (!exactRelationshipSet || !exactMethod || unsupportedSyntax || !exactStatements)
            {
                AddOnce(
                    violations,
                    new ArchitectureViolation(
                        RuleIds.CrossModuleRelationalBridge,
                        source.Path,
                        "The relational bridge file must contain only the exact approved relationship set and syntax."));
            }
        }
    }

    private static bool IsExactNullGuard(ExpressionStatementSyntax statement) =>
        string.Equals(
            statement.Expression.WithoutTrivia().ToString(),
            "ArgumentNullException.ThrowIfNull(modelBuilder)",
            StringComparison.Ordinal);

    private static bool TryReadBridgeRelationship(
        ExpressionStatementSyntax statement,
        out BridgeRelationship? relationship)
    {
        InvocationExpressionSyntax[] calls = statement.Expression
            .DescendantNodesAndSelf()
            .OfType<InvocationExpressionSyntax>()
            .Reverse()
            .ToArray();
        string[] methods = calls.Select(GetInvokedMethodName).ToArray();
        string[] expectedWithoutPrincipal = ["Entity", "HasOne", "WithMany", "HasForeignKey", "OnDelete", "HasConstraintName"];
        string[] expectedWithPrincipal = ["Entity", "HasOne", "WithMany", "HasForeignKey", "HasPrincipalKey", "OnDelete", "HasConstraintName"];
        bool hasPrincipal = methods.SequenceEqual(expectedWithPrincipal, StringComparer.Ordinal);
        if (!hasPrincipal && !methods.SequenceEqual(expectedWithoutPrincipal, StringComparer.Ordinal))
        {
            relationship = null;
            return false;
        }

        string[] entity = ReadStringArguments(calls[0]);
        string[] principal = ReadStringArguments(calls[1]);
        string[] foreignKeys = ReadStringArguments(calls[3]);
        string[] principalKeys = hasPrincipal ? ReadStringArguments(calls[4]) : [];
        string[] constraint = ReadStringArguments(calls[^1]);
        if (entity.Length != 1 || principal.Length != 1 || foreignKeys.Length == 0 || constraint.Length != 1)
        {
            relationship = null;
            return false;
        }

        relationship = new BridgeRelationship(
            entity[0],
            principal[0],
            foreignKeys,
            principalKeys,
            constraint[0]);
        return true;
    }

    private static string GetInvokedMethodName(InvocationExpressionSyntax invocation) =>
        invocation.Expression switch
        {
            MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
            IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
            _ => string.Empty,
        };

    private static string[] ReadStringArguments(InvocationExpressionSyntax invocation) =>
        invocation.ArgumentList.Arguments
            .Select(argument => argument.Expression)
            .OfType<LiteralExpressionSyntax>()
            .Where(literal => literal.IsKind(SyntaxKind.StringLiteralExpression))
            .Select(literal => literal.Token.ValueText)
            .ToArray();

    private static bool BridgeRelationshipsEqual(BridgeRelationship left, BridgeRelationship? right) =>
        right is not null &&
        string.Equals(left.DependentType, right.DependentType, StringComparison.Ordinal) &&
        string.Equals(left.PrincipalType, right.PrincipalType, StringComparison.Ordinal) &&
        left.ForeignKeys.SequenceEqual(right.ForeignKeys, StringComparer.Ordinal) &&
        left.PrincipalKeys.SequenceEqual(right.PrincipalKeys, StringComparer.Ordinal) &&
        string.Equals(left.ConstraintName, right.ConstraintName, StringComparison.Ordinal);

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
            if (!memberAccess.DescendantNodesAndSelf().OfType<LiteralExpressionSyntax>()
                .Any(literal => literal.IsKind(SyntaxKind.StringLiteralExpression)))
            {
                yield return memberAccess.ToString();
            }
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

    private sealed record BridgeRelationship(
        string DependentType,
        string PrincipalType,
        IReadOnlyList<string> ForeignKeys,
        IReadOnlyList<string> PrincipalKeys,
        string ConstraintName);
}
