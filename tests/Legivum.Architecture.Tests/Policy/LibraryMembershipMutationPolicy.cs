using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Legivum.Architecture.Tests.Policy;

internal static partial class LibraryMembershipMutationPolicy
{
    private const string ApprovedWriterPath =
        "src/Modules/Libraries/Features/Sync/LibrarySyncMutationWriter.cs";
    private const string UnresolvedSqlValue = "{legivum-unresolved-sql-value}";

    private static readonly HashSet<string> DirectMutationMethods =
    [
        "Add",
        "AddAsync",
        "AddRange",
        "AddRangeAsync",
        "Remove",
        "RemoveRange",
        "Update",
        "UpdateRange",
    ];

    private static readonly HashSet<string> BulkMutationMethods =
    [
        "ExecuteDelete",
        "ExecuteDeleteAsync",
        "ExecuteUpdate",
        "ExecuteUpdateAsync",
    ];

    private static readonly HashSet<string> RawSqlMutationMethods =
    [
        "ExecuteSql",
        "ExecuteSqlAsync",
        "ExecuteSqlRaw",
        "ExecuteSqlRawAsync",
        "ExecuteSqlInterpolated",
        "ExecuteSqlInterpolatedAsync",
    ];

    private static readonly HashSet<string> RawSqlQueryMethods =
    [
        "FromSql",
        "FromSqlRaw",
        "FromSqlInterpolated",
    ];

    private static readonly HashSet<string> TrackingMutationMethods =
    [
        "SetValues",
    ];

    public static void Evaluate(
        SourceFile source,
        CompilationUnitSyntax root,
        SemanticModel semanticModel,
        ICollection<ArchitectureViolation> violations)
    {
        if (string.Equals(source.Path, ApprovedWriterPath, StringComparison.Ordinal))
        {
            return;
        }

        foreach (InvocationExpressionSyntax invocation in
            root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            string method = GetInvokedMethodName(invocation);
            bool violates = DirectMutationMethods.Contains(method)
                ? invocation.ArgumentList.Arguments.Any(argument =>
                    TargetsMembership(argument.Expression, semanticModel))
                : BulkMutationMethods.Contains(method)
                    ? BulkInvocationTargetsMembership(invocation, semanticModel)
                    : method is "CreateOwner" or "CreateInvited"
                        ? IsLibraryMembershipFactory(invocation, semanticModel)
                        : method is "ChangeRole" or "AssignSyncVersion"
                            ? InvocationReceiverTargetsMembership(invocation, semanticModel)
                            : TrackingMutationMethods.Contains(method)
                                ? InvocationTargetsMembershipTrackingEntry(invocation, semanticModel)
                                : InvokesMembershipMutatorDelegate(invocation, semanticModel);

            if (violates)
            {
                AddViolation(source, method, violations);
            }

            if (RawSqlMutationMethods.Contains(method))
            {
                EvaluateRawSqlArguments(
                    source,
                    invocation.ArgumentList.Arguments,
                    semanticModel,
                    allowsParameterizedValues: method.Contains("Interpolated", StringComparison.Ordinal),
                    violations);
            }


            if (RawSqlQueryMethods.Contains(method) &&
                InvocationReceiverTargetsMembership(invocation, semanticModel))
            {
                EvaluateRawSqlArguments(
                    source,
                    invocation.ArgumentList.Arguments,
                    semanticModel,
                    allowsParameterizedValues: method.Contains("Interpolated", StringComparison.Ordinal),
                    violations);
            }
        }

        foreach (AssignmentExpressionSyntax assignment in root.DescendantNodes()
            .OfType<AssignmentExpressionSyntax>())
        {
            if (IsCommandTextAssignment(assignment.Left))
            {
                EvaluateRawSqlExpression(
                    source,
                    assignment.Right,
                    semanticModel,
                    allowsParameterizedValues: false,
                    violations);
            }

            if (AssignmentTargetsMembership(assignment.Left, semanticModel))
            {
                AddViolation(source, "tracked membership assignment", violations);
            }
        }

        foreach (ObjectCreationExpressionSyntax creation in root.DescendantNodes()
            .OfType<ObjectCreationExpressionSyntax>()
            .Where(creation => creation.Type.ToString().EndsWith("NpgsqlCommand", StringComparison.Ordinal)))
        {
            if (creation.ArgumentList is not null)
            {
                EvaluateRawSqlArguments(
                    source,
                    creation.ArgumentList.Arguments.Take(1),
                    semanticModel,
                    allowsParameterizedValues: false,
                    violations);
            }
        }
    }

    private static bool BulkInvocationTargetsMembership(
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel)
    {
        if (InvocationReceiverTargetsMembership(invocation, semanticModel))
        {
            return true;
        }

        return invocation.ArgumentList.Arguments.Any(argument =>
            TargetsMembership(argument.Expression, semanticModel));
    }

    private static bool InvocationReceiverTargetsMembership(
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel) =>
        invocation.Expression is MemberAccessExpressionSyntax member &&
        TargetsMembership(member.Expression, semanticModel);

    private static bool InvocationTargetsMembershipTrackingEntry(
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel) =>
        invocation.Expression is MemberAccessExpressionSyntax member &&
        TargetsMembershipTrackingEntry(member.Expression, semanticModel, []);

    private static bool InvokesMembershipMutatorDelegate(
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel) =>
        IsMembershipMutatorDelegate(invocation.Expression, semanticModel, []);

    private static bool IsMembershipMutatorDelegate(
        ExpressionSyntax expression,
        SemanticModel semanticModel,
        HashSet<ISymbol> visitedSymbols)
    {
        expression = Unwrap(expression);
        if (expression is MemberAccessExpressionSyntax member)
        {
            if (member.Name.Identifier.ValueText is "ChangeRole" or "AssignSyncVersion" &&
                TargetsMembership(member.Expression, semanticModel))
            {
                return true;
            }

            if (string.Equals(member.Name.Identifier.ValueText, "Invoke", StringComparison.Ordinal))
            {
                return IsMembershipMutatorDelegate(
                    member.Expression,
                    semanticModel,
                    visitedSymbols);
            }
        }

        ISymbol? symbol = semanticModel.GetSymbolInfo(expression).Symbol;
        if (symbol is not null && visitedSymbols.Add(symbol) &&
            TryGetInitializer(symbol, out ExpressionSyntax? initializer))
        {
            return IsMembershipMutatorDelegate(
                initializer!,
                SemanticModelFor(initializer!, semanticModel),
                visitedSymbols);
        }

        return expression switch
        {
            ObjectCreationExpressionSyntax creation when creation.ArgumentList is not null =>
                creation.ArgumentList.Arguments.Any(argument =>
                    IsMembershipMutatorDelegate(
                        argument.Expression,
                        semanticModel,
                        visitedSymbols)),
            ConditionalExpressionSyntax conditional =>
                IsMembershipMutatorDelegate(
                    conditional.WhenTrue,
                    semanticModel,
                    visitedSymbols) ||
                IsMembershipMutatorDelegate(
                    conditional.WhenFalse,
                    semanticModel,
                    visitedSymbols),
            _ => false,
        };
    }

    private static bool IsLibraryMembershipFactory(
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel)
    {
        if (ContainsMembershipType(semanticModel.GetSymbolInfo(invocation).Symbol is IMethodSymbol method
                ? method.ContainingType
                : null))
        {
            return true;
        }

        return invocation.Expression is MemberAccessExpressionSyntax member &&
            NamesMembershipType(member.Expression);
    }

    private static bool AssignmentTargetsMembership(
        ExpressionSyntax left,
        SemanticModel semanticModel)
    {
        if (left is not MemberAccessExpressionSyntax member)
        {
            return false;
        }

        if (TargetsMembership(member.Expression, semanticModel))
        {
            return true;
        }

        return TargetsMembershipTrackingEntry(member.Expression, semanticModel, []);
    }

    private static bool IsCommandTextAssignment(ExpressionSyntax left) =>
        left is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "CommandText" } ||
        left is IdentifierNameSyntax { Identifier.ValueText: "CommandText" } &&
        left.Ancestors().OfType<ObjectCreationExpressionSyntax>().Any();

    private static bool TargetsMembershipTrackingEntry(
        ExpressionSyntax expression,
        SemanticModel semanticModel,
        HashSet<ISymbol> visitedSymbols)
    {
        expression = Unwrap(expression);
        if (expression is InvocationExpressionSyntax invocation)
        {
            string method = GetInvokedMethodName(invocation);
            if (method is "Entry" or "Attach" &&
                invocation.ArgumentList.Arguments.Any(argument =>
                    TargetsMembership(argument.Expression, semanticModel)))
            {
                return true;
            }

            if (invocation.Expression is MemberAccessExpressionSyntax member &&
                TargetsMembershipTrackingEntry(member.Expression, semanticModel, visitedSymbols))
            {
                return true;
            }
        }

        if (expression is MemberAccessExpressionSyntax memberAccess)
        {
            return TargetsMembershipTrackingEntry(
                memberAccess.Expression,
                semanticModel,
                visitedSymbols);
        }

        ISymbol? symbol = semanticModel.GetSymbolInfo(expression).Symbol;
        if (symbol is not null && visitedSymbols.Add(symbol) &&
            TryGetInitializer(symbol, out ExpressionSyntax? initializer))
        {
            return TargetsMembershipTrackingEntry(
                initializer!,
                SemanticModelFor(initializer!, semanticModel),
                visitedSymbols);
        }

        return false;
    }

    private static bool TargetsMembership(
        ExpressionSyntax expression,
        SemanticModel semanticModel) =>
        TargetsMembership(expression, semanticModel, []);

    private static bool TargetsMembership(
        ExpressionSyntax expression,
        SemanticModel semanticModel,
        HashSet<ISymbol> visitedSymbols)
    {
        expression = Unwrap(expression);
        TypeInfo typeInfo = semanticModel.GetTypeInfo(expression);
        if (ContainsMembershipType(typeInfo.Type) ||
            ContainsMembershipType(typeInfo.ConvertedType))
        {
            return true;
        }

        ISymbol? symbol = semanticModel.GetSymbolInfo(expression).Symbol;
        if (ContainsMembershipType(SymbolType(symbol)) ||
            symbol is IMethodSymbol method && method.TypeArguments.Any(ContainsMembershipType))
        {
            return true;
        }

        if (symbol is not null && visitedSymbols.Add(symbol) &&
            TryGetInitializer(symbol, out ExpressionSyntax? initializer) &&
            TargetsMembership(
                initializer!,
                SemanticModelFor(initializer!, semanticModel),
                visitedSymbols))
        {
            return true;
        }

        if (expression is CastExpressionSyntax transparentCast &&
            TargetsMembership(transparentCast.Expression, semanticModel, visitedSymbols))
        {
            return true;
        }

        if (expression is ConditionalExpressionSyntax transparentConditional &&
            (TargetsMembership(transparentConditional.WhenTrue, semanticModel, visitedSymbols) ||
                TargetsMembership(transparentConditional.WhenFalse, semanticModel, visitedSymbols)))
        {
            return true;
        }

        if (expression is ElementAccessExpressionSyntax transparentElement &&
            TargetsMembership(transparentElement.Expression, semanticModel, visitedSymbols))
        {
            return true;
        }

        if (expression is InvocationExpressionSyntax transparentInvocation &&
            InvocationReturnsMembership(transparentInvocation, semanticModel, visitedSymbols))
        {
            return true;
        }

        bool reliableNonMembershipType = IsReliableType(typeInfo.Type) ||
            IsReliableType(typeInfo.ConvertedType);
        if (reliableNonMembershipType)
        {
            return false;
        }

        return expression switch
        {
            ElementAccessExpressionSyntax element =>
                TargetsMembership(element.Expression, semanticModel, visitedSymbols),
            InvocationExpressionSyntax invocation =>
                InvocationFallbackTargetsMembership(invocation, semanticModel, visitedSymbols),
            MemberAccessExpressionSyntax member =>
                TargetsMembership(member.Expression, semanticModel, visitedSymbols),
            ConditionalExpressionSyntax conditional =>
                TargetsMembership(conditional.WhenTrue, semanticModel, visitedSymbols) ||
                TargetsMembership(conditional.WhenFalse, semanticModel, visitedSymbols),
            CastExpressionSyntax cast =>
                NamesMembershipType(cast.Type) ||
                TargetsMembership(cast.Expression, semanticModel, visitedSymbols),
            ObjectCreationExpressionSyntax creation => NamesMembershipType(creation.Type),
            ArrayCreationExpressionSyntax array =>
                NamesMembershipType(array.Type.ElementType) ||
                (array.Initializer?.Expressions.Any(item =>
                    TargetsMembership(item, semanticModel, visitedSymbols)) ?? false),
            ImplicitArrayCreationExpressionSyntax array =>
                array.Initializer.Expressions.Any(item =>
                    TargetsMembership(item, semanticModel, visitedSymbols)),
            IdentifierNameSyntax identifier =>
                string.Equals(identifier.Identifier.ValueText, "membership", StringComparison.Ordinal) ||
                NamesMembershipType(identifier),
            _ => NamesMembershipType(expression),
        };
    }

    private static bool InvocationReturnsMembership(
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel,
        HashSet<ISymbol> visitedSymbols)
    {
        IMethodSymbol? method = semanticModel.GetSymbolInfo(invocation).Symbol as IMethodSymbol;
        var taintedParameters = new HashSet<string>(StringComparer.Ordinal);
        ParameterListSyntax? syntaxParameters = FindInvokedDeclaration(
            invocation,
            semanticModel)?.ParameterList;
        int parameterCount = method?.Parameters.Length ?? syntaxParameters?.Parameters.Count ?? 0;
        for (int index = 0; index < parameterCount &&
            index < invocation.ArgumentList.Arguments.Count; index++)
        {
            if (TargetsMembership(
                invocation.ArgumentList.Arguments[index].Expression,
                semanticModel,
                visitedSymbols))
            {
                taintedParameters.Add(
                    method?.OriginalDefinition.Parameters[index].Name ??
                    syntaxParameters!.Parameters[index].Identifier.ValueText);
            }
        }

        if (taintedParameters.Count == 0)
        {
            return false;
        }

        IEnumerable<SyntaxNode> declarations = method is null
            ? [FindInvokedDeclaration(invocation, semanticModel)!]
            : method.OriginalDefinition.DeclaringSyntaxReferences
                .Select(reference => reference.GetSyntax())
                .Concat(FindInvokedDeclaration(invocation, semanticModel) is { } matchingLocal
                    ? [matchingLocal]
                    : [])
                .Distinct();
        foreach (SyntaxNode syntax in declarations.Where(declaration => declaration is not null))
        {
            SemanticModel declarationModel = semanticModel.Compilation.GetSemanticModel(
                syntax.SyntaxTree,
                ignoreAccessibility: true);
            IEnumerable<ExpressionSyntax> returnedExpressions = syntax switch
            {
                LocalFunctionStatementSyntax local => ReturnExpressions(
                    local.ExpressionBody?.Expression,
                    local.Body),
                MethodDeclarationSyntax declaredMethod => ReturnExpressions(
                    declaredMethod.ExpressionBody?.Expression,
                    declaredMethod.Body),
                _ => [],
            };

            if (returnedExpressions.Any(returned =>
                FlowsFromParameters(returned, declarationModel, taintedParameters, [])))
            {
                return true;
            }
        }

        return false;
    }

    private static LocalFunctionStatementSyntax? FindInvokedDeclaration(
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel)
    {
        string name = GetInvokedMethodName(invocation);
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        return semanticModel.SyntaxTree.GetRoot()
            .DescendantNodes()
            .OfType<LocalFunctionStatementSyntax>()
            .FirstOrDefault(candidate =>
                string.Equals(candidate.Identifier.ValueText, name, StringComparison.Ordinal) &&
                candidate.ParameterList.Parameters.Count == invocation.ArgumentList.Arguments.Count);
    }

    private static IEnumerable<ExpressionSyntax> ReturnExpressions(
        ExpressionSyntax? expressionBody,
        BlockSyntax? body)
    {
        if (expressionBody is not null)
        {
            yield return expressionBody;
        }

        if (body is not null)
        {
            foreach (ReturnStatementSyntax statement in body.DescendantNodes()
                .OfType<ReturnStatementSyntax>())
            {
                if (statement.Expression is not null)
                {
                    yield return statement.Expression;
                }
            }
        }
    }

    private static bool FlowsFromParameters(
        ExpressionSyntax expression,
        SemanticModel semanticModel,
        HashSet<string> parameters,
        HashSet<ISymbol> visitedSymbols)
    {
        expression = Unwrap(expression);
        ISymbol? symbol = semanticModel.GetSymbolInfo(expression).Symbol;
        if (symbol is IParameterSymbol parameter && parameters.Contains(parameter.Name))
        {
            return true;
        }

        if (symbol is not null && visitedSymbols.Add(symbol) &&
            TryGetInitializer(symbol, out ExpressionSyntax? initializer) &&
            FlowsFromParameters(
                initializer!,
                SemanticModelFor(initializer!, semanticModel),
                parameters,
                visitedSymbols))
        {
            return true;
        }

        return expression switch
        {
            CastExpressionSyntax cast =>
                FlowsFromParameters(cast.Expression, semanticModel, parameters, visitedSymbols),
            ConditionalExpressionSyntax conditional =>
                FlowsFromParameters(
                    conditional.WhenTrue,
                    semanticModel,
                    parameters,
                    visitedSymbols) ||
                FlowsFromParameters(
                    conditional.WhenFalse,
                    semanticModel,
                    parameters,
                    visitedSymbols),
            _ => false,
        };
    }

    private static bool InvocationFallbackTargetsMembership(
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel,
        HashSet<ISymbol> visitedSymbols)
    {
        if (NamesMembershipType(invocation.Expression))
        {
            return true;
        }

        if (invocation.Expression is MemberAccessExpressionSyntax member &&
            TargetsMembership(member.Expression, semanticModel, visitedSymbols))
        {
            return true;
        }

        IMethodSymbol? method = semanticModel.GetSymbolInfo(invocation).Symbol as IMethodSymbol;
        if (method is not null)
        {
            foreach (SyntaxReference declaration in method.DeclaringSyntaxReferences)
            {
                SyntaxNode syntax = declaration.GetSyntax();
                if (syntax is LocalFunctionStatementSyntax localFunction &&
                    NamesMembershipType(localFunction.ReturnType))
                {
                    return true;
                }
            }
        }

        return invocation.ArgumentList.Arguments.Any(argument =>
            TargetsMembership(argument.Expression, semanticModel, visitedSymbols));
    }

    private static bool ContainsMembershipType(ITypeSymbol? type)
    {
        if (type is null)
        {
            return false;
        }

        if (string.Equals(type.Name, "LibraryMembership", StringComparison.Ordinal))
        {
            return true;
        }

        if (type is IArrayTypeSymbol array)
        {
            return ContainsMembershipType(array.ElementType);
        }

        return type is INamedTypeSymbol named &&
            named.TypeArguments.Any(ContainsMembershipType);
    }

    private static bool IsReliableType(ITypeSymbol? type) =>
        type is not null && type.TypeKind is not TypeKind.Dynamic and not TypeKind.Error and
            not TypeKind.TypeParameter;

    private static ITypeSymbol? SymbolType(ISymbol? symbol) =>
        symbol switch
        {
            ILocalSymbol local => local.Type,
            IParameterSymbol parameter => parameter.Type,
            IFieldSymbol field => field.Type,
            IPropertySymbol property => property.Type,
            IMethodSymbol method => method.ReturnType,
            _ => null,
        };

    private static bool TryGetInitializer(ISymbol symbol, out ExpressionSyntax? initializer)
    {
        foreach (SyntaxReference declaration in symbol.DeclaringSyntaxReferences)
        {
            SyntaxNode syntax = declaration.GetSyntax();
            initializer = syntax switch
            {
                VariableDeclaratorSyntax variable => variable.Initializer?.Value,
                PropertyDeclarationSyntax property =>
                    property.Initializer?.Value ?? property.ExpressionBody?.Expression,
                ParameterSyntax parameter => parameter.Default?.Value,
                _ => null,
            };
            if (initializer is not null)
            {
                return true;
            }
        }

        initializer = null;
        return false;
    }

    private static void EvaluateRawSqlArguments(
        SourceFile source,
        IEnumerable<ArgumentSyntax> arguments,
        SemanticModel semanticModel,
        bool allowsParameterizedValues,
        ICollection<ArchitectureViolation> violations)
    {
        ArgumentSyntax? sqlArgument = arguments.FirstOrDefault();
        if (sqlArgument is null)
        {
            AddViolation(source, "unverifiable raw SQL", violations);
            return;
        }

        EvaluateRawSqlExpression(
            source,
            sqlArgument.Expression,
            semanticModel,
            allowsParameterizedValues,
            violations);
    }

    private static void EvaluateRawSqlExpression(
        SourceFile source,
        ExpressionSyntax expression,
        SemanticModel semanticModel,
        bool allowsParameterizedValues,
        ICollection<ArchitectureViolation> violations)
    {
        string? sql = ResolveString(expression, semanticModel, []);
        if (sql is null)
        {
            AddViolation(source, "unverifiable raw SQL", violations);
            return;
        }

        if ((!allowsParameterizedValues &&
                sql.Contains(UnresolvedSqlValue, StringComparison.Ordinal)) ||
            ContainsMembershipDml(sql))
        {
            AddViolation(source, "raw membership DML", violations);
        }
    }

    private static string? ResolveString(
        ExpressionSyntax expression,
        SemanticModel semanticModel,
        HashSet<ISymbol> visitedSymbols)
    {
        expression = Unwrap(expression);
        Optional<object?> constant = semanticModel.GetConstantValue(expression);
        if (constant.HasValue && constant.Value is string value)
        {
            return value;
        }

        switch (expression)
        {
            case LiteralExpressionSyntax literal when
                literal.IsKind(SyntaxKind.StringLiteralExpression):
                return literal.Token.ValueText;
            case BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.AddExpression):
                {
                    string? left = ResolveString(binary.Left, semanticModel, visitedSymbols);
                    string? right = ResolveString(binary.Right, semanticModel, visitedSymbols);
                    return left is null || right is null ? null : left + right;
                }
            case InterpolatedStringExpressionSyntax interpolated:
                {
                    var builder = new StringBuilder();
                    foreach (InterpolatedStringContentSyntax content in interpolated.Contents)
                    {
                        if (content is InterpolatedStringTextSyntax text)
                        {
                            builder.Append(text.TextToken.ValueText);
                            continue;
                        }

                        var interpolation = (InterpolationSyntax)content;
                        string? resolved = ResolveString(
                            interpolation.Expression,
                            semanticModel,
                            visitedSymbols);
                        builder.Append(resolved ?? UnresolvedSqlValue);
                    }

                    return builder.ToString();
                }
        }

        ISymbol? symbol = semanticModel.GetSymbolInfo(expression).Symbol;
        if (symbol is IFieldSymbol { HasConstantValue: true, ConstantValue: string fieldValue })
        {
            return fieldValue;
        }

        if (symbol is ILocalSymbol { HasConstantValue: true, ConstantValue: string localValue })
        {
            return localValue;
        }

        if (symbol is not null && visitedSymbols.Add(symbol) &&
            TryGetInitializer(symbol, out ExpressionSyntax? initializer))
        {
            return ResolveString(
                initializer!,
                SemanticModelFor(initializer!, semanticModel),
                visitedSymbols);
        }

        return null;
    }

    private static bool ContainsMembershipDml(string sql)
    {
        string normalized = SqlCommentPattern().Replace(sql, " ")
            .Replace("\"", string.Empty, StringComparison.Ordinal)
            .Replace("[", string.Empty, StringComparison.Ordinal)
            .Replace("]", string.Empty, StringComparison.Ordinal);
        return MembershipDmlPattern().IsMatch(normalized);
    }

    private static ExpressionSyntax Unwrap(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        return expression;
    }

    private static SemanticModel SemanticModelFor(
        SyntaxNode node,
        SemanticModel currentModel) =>
        ReferenceEquals(node.SyntaxTree, currentModel.SyntaxTree)
            ? currentModel
            : currentModel.Compilation.GetSemanticModel(
                node.SyntaxTree,
                ignoreAccessibility: true);

    private static bool NamesMembershipType(SyntaxNode syntax) =>
        syntax.DescendantNodesAndSelf()
            .OfType<SimpleNameSyntax>()
            .Any(name => string.Equals(
                name.Identifier.ValueText,
                "LibraryMembership",
                StringComparison.Ordinal));

    private static string GetInvokedMethodName(InvocationExpressionSyntax invocation) =>
        invocation.Expression switch
        {
            MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
            IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
            GenericNameSyntax generic => generic.Identifier.ValueText,
            _ => string.Empty,
        };

    private static void AddViolation(
        SourceFile source,
        string mutation,
        ICollection<ArchitectureViolation> violations)
    {
        if (violations.Any(violation =>
            violation.RuleId == RuleIds.LibraryMembershipMutationBoundary &&
            string.Equals(violation.Path, source.Path, StringComparison.Ordinal)))
        {
            return;
        }

        violations.Add(new ArchitectureViolation(
            RuleIds.LibraryMembershipMutationBoundary,
            source.Path,
            $"Library membership mutation must use LibrarySyncMutationWriter: {mutation}."));
    }

    [GeneratedRegex(
        @"(?:\bINSERT\s+INTO|\bUPDATE(?:\s+ONLY)?|\bDELETE\s+FROM(?:\s+ONLY)?|\bTRUNCATE(?:\s+TABLE)?(?:\s+ONLY)?|\bMERGE\s+INTO|\bCOPY|\bALTER\s+TABLE|\bDROP\s+TABLE)\s+(?:libraries\s*\.\s*)?library_memberships\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MembershipDmlPattern();

    [GeneratedRegex(@"--[^\r\n]*|/\*.*?\*/", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex SqlCommentPattern();
}
