namespace Legivum.Modules.Libraries.Domain;

/// <summary>
/// The categories of one library as they lie under each other. Each has at most
/// one parent, none lies under itself, and there are at most
/// <see cref="MaximumDepth" /> levels.
/// </summary>
internal sealed class CategoryTree
{
    internal const int MaximumDepth = 4;

    private readonly Dictionary<Guid, Guid?> parents;

    internal CategoryTree(IEnumerable<BookCategory> categories) =>
        parents = categories.ToDictionary(category => category.Id, category => category.ParentId);

    internal bool Contains(Guid id) => parents.ContainsKey(id);

    internal Guid? ParentOf(Guid id) => parents[id];

    /// <summary>Puts a category, new or not, under another or at the top.</summary>
    internal void Place(Guid id, Guid? parentId) => parents[id] = parentId;

    internal void Remove(Guid id) => parents.Remove(id);

    internal bool HasChildren(Guid id) => parents.ContainsValue(id);

    /// <summary>The category and everything below it.</summary>
    internal HashSet<Guid> WithDescendants(Guid id)
    {
        HashSet<Guid> found = [id];
        ILookup<Guid?, Guid> children = parents.ToLookup(pair => pair.Value, pair => pair.Key);
        var open = new Queue<Guid>(found);
        while (open.TryDequeue(out Guid next))
        {
            foreach (Guid child in children[next].Where(found.Add))
            {
                open.Enqueue(child);
            }
        }
        return found;
    }

    internal CategoryTreeFault Check()
    {
        CategoryTreeFault worst = CategoryTreeFault.None;
        foreach (Guid id in parents.Keys)
        {
            int depth = 1;
            HashSet<Guid> passed = [id];
            for (Guid? above = parents[id]; above is Guid parent; above = parents[parent])
            {
                if (!passed.Add(parent))
                {
                    return CategoryTreeFault.Circle;
                }
                if (!parents.ContainsKey(parent))
                {
                    return CategoryTreeFault.UnknownParent;
                }
                depth++;
            }
            if (depth > MaximumDepth)
            {
                worst = CategoryTreeFault.TooDeep;
            }
        }
        return worst;
    }
}

internal enum CategoryTreeFault
{
    None,
    UnknownParent,
    Circle,
    TooDeep,
}
