namespace Legivum.Modules.Libraries.Domain;

/// <summary>
/// Subjects that mean the same in every Legivum, whatever a library calls its
/// category and whatever language it speaks. The codes are stored and may be
/// compared between installations: add new ones, never change or reuse one.
/// </summary>
internal static class CommonSubjects
{
    internal const int MaximumCodeLength = 40;

    internal static IReadOnlyList<string> All { get; } =
    [
        "novel",
        "short-stories",
        "poetry",
        "plays",
        "crime-fiction",
        "science-fiction",
        "fantasy",
        "historical-fiction",
        "comics",
        "children",
        "young-adult",
        "essays",
        "memoirs",
        "biography",
        "philosophy",
        "religion",
        "mythology",
        "psychology",
        "society",
        "politics",
        "law",
        "economics",
        "business",
        "history",
        "archaeology",
        "travel",
        "language",
        "literary-studies",
        "art",
        "architecture",
        "music",
        "film-and-theatre",
        "photography",
        "sport",
        "health",
        "food",
        "hobbies",
        "nature",
        "science",
        "mathematics",
        "computing",
        "engineering",
        "education",
        "reference",
    ];

    internal static bool IsKnown(string code) => All.Contains(code, StringComparer.Ordinal);
}
