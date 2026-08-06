namespace Legivum.Architecture.Tests.Policy;

public static class ProjectGraphPolicy
{
    public static IReadOnlyList<ArchitectureViolation> Evaluate(ProjectGraph graph)
    {
        var violations = new List<ArchitectureViolation>();

        foreach (ProjectNode project in graph.Projects.Values.OrderBy(project => project.Path, StringComparer.Ordinal))
        {
            ProjectKind sourceKind = Classify(project.Path);
            if (sourceKind == ProjectKind.Unknown)
            {
                violations.Add(new ArchitectureViolation(
                    RuleIds.ProjectDependencyDirection,
                    project.Path,
                    "Production project is outside the recognized Host, Management, Migrator, BuildingBlocks, or Modules boundaries."));
                continue;
            }

            foreach (string reference in project.References)
            {
                ProjectKind targetKind = Classify(reference);
                if (!IsAllowed(sourceKind, targetKind))
                {
                    violations.Add(new ArchitectureViolation(
                        RuleIds.ProjectDependencyDirection,
                        project.Path,
                        $"Production project dependency is not allowed: {project.Path} -> {reference}."));
                }
            }
        }

        violations.AddRange(FindCycles(graph));
        return violations;
    }

    private static bool IsAllowed(ProjectKind source, ProjectKind target)
    {
        return source switch
        {
            ProjectKind.BuildingBlocks => false,
            ProjectKind.Module => target is ProjectKind.BuildingBlocks or ProjectKind.Module,
            ProjectKind.Host or ProjectKind.Management or ProjectKind.Migrator =>
                target is ProjectKind.BuildingBlocks or ProjectKind.Module,
            _ => false,
        };
    }

    private static ProjectKind Classify(string path)
    {
        string normalized = SourceFile.Normalize(path);
        if (normalized.StartsWith("src/BuildingBlocks/", StringComparison.Ordinal))
        {
            return ProjectKind.BuildingBlocks;
        }
        if (normalized.StartsWith("src/Legivum.Host/", StringComparison.Ordinal))
        {
            return ProjectKind.Host;
        }
        if (normalized.StartsWith("src/Legivum.Migrator/", StringComparison.Ordinal))
        {
            return ProjectKind.Migrator;
        }
        if (normalized.StartsWith("src/Legivum.Management/", StringComparison.Ordinal))
        {
            return ProjectKind.Management;
        }
        if (normalized.StartsWith("src/Modules/", StringComparison.Ordinal))
        {
            return ProjectKind.Module;
        }
        return ProjectKind.Unknown;
    }

    private static IEnumerable<ArchitectureViolation> FindCycles(ProjectGraph graph)
    {
        var state = new Dictionary<string, VisitState>(StringComparer.Ordinal);
        var stack = new List<string>();
        var reported = new HashSet<string>(StringComparer.Ordinal);

        foreach (string project in graph.Projects.Keys.Order(StringComparer.Ordinal))
        {
            foreach (ArchitectureViolation violation in Visit(project))
            {
                yield return violation;
            }
        }

        IEnumerable<ArchitectureViolation> Visit(string project)
        {
            if (state.GetValueOrDefault(project) == VisitState.Complete)
            {
                yield break;
            }
            if (state.GetValueOrDefault(project) == VisitState.Visiting)
            {
                int cycleStart = stack.IndexOf(project);
                string[] cycle = stack.Skip(cycleStart).Append(project).ToArray();
                string signature = string.Join(" -> ", cycle);
                if (reported.Add(signature))
                {
                    yield return new ArchitectureViolation(
                        RuleIds.ProjectDependencyCycle,
                        project,
                        $"Production project dependency cycle detected: {signature}.");
                }
                yield break;
            }

            state[project] = VisitState.Visiting;
            stack.Add(project);
            if (graph.Projects.TryGetValue(project, out ProjectNode? node))
            {
                foreach (string reference in node.References.Where(graph.Projects.ContainsKey).Order(StringComparer.Ordinal))
                {
                    foreach (ArchitectureViolation violation in Visit(reference))
                    {
                        yield return violation;
                    }
                }
            }
            stack.RemoveAt(stack.Count - 1);
            state[project] = VisitState.Complete;
        }
    }

    private enum ProjectKind
    {
        Unknown,
        BuildingBlocks,
        Host,
        Management,
        Migrator,
        Module,
    }

    private enum VisitState
    {
        Unvisited,
        Visiting,
        Complete,
    }
}
