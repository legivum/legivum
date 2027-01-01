using System.Text.Json;
using System.Text.Json.Serialization;

namespace Legivum.Modules.Libraries.Domain;

/// <summary>
/// A change of the categories of many books that a program proposed and a person
/// has to agree to. It is carried out at most once, and kept for a while so that
/// it can be undone.
/// </summary>
internal sealed class CategoryPlan
{
    internal const int TokenHashBytes = 32;

    private CategoryPlan()
    {
    }

    internal Guid Id { get; private set; }
    internal Guid LibraryId { get; private set; }
    internal Guid AccountId { get; private set; }
    // The access key or connection that prepared it; no other may carry it out.
    internal Guid CredentialId { get; private set; }
    internal byte[] TokenHash { get; private set; } = [];
    internal string Content { get; private set; } = string.Empty;
    internal int BookCount { get; private set; }
    internal DateTimeOffset CreatedAt { get; private set; }
    internal DateTimeOffset ExpiresAt { get; private set; }
    internal DateTimeOffset? CarriedOutAt { get; private set; }
    internal DateTimeOffset? UndoneAt { get; private set; }

    internal static CategoryPlan Create(
        Guid libraryId,
        Guid accountId,
        Guid credentialId,
        byte[] tokenHash,
        CategoryPlanContent content,
        DateTimeOffset now,
        DateTimeOffset expiresAt)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (libraryId == Guid.Empty ||
            accountId == Guid.Empty ||
            credentialId == Guid.Empty ||
            tokenHash.Length != TokenHashBytes ||
            content.ChangeCount == 0 ||
            now.Offset != TimeSpan.Zero ||
            expiresAt <= now)
        {
            throw new ArgumentException("The category plan is invalid.");
        }
        return new CategoryPlan
        {
            Id = Guid.CreateVersion7(),
            LibraryId = libraryId,
            AccountId = accountId,
            CredentialId = credentialId,
            TokenHash = [.. tokenHash],
            Content = JsonSerializer.Serialize(content, JsonSerializerOptions.Web),
            BookCount = content.Books.Count,
            CreatedAt = now,
            ExpiresAt = expiresAt,
        };
    }

    internal CategoryPlanContent ReadContent() =>
        JsonSerializer.Deserialize<CategoryPlanContent>(Content, JsonSerializerOptions.Web) ??
            throw new InvalidOperationException("The category plan has no content.");

    internal void CarryOut(DateTimeOffset now)
    {
        if (CarriedOutAt is not null || now >= ExpiresAt)
        {
            throw new InvalidOperationException("The category plan cannot be carried out.");
        }
        CarriedOutAt = now > CreatedAt ? now : CreatedAt;
    }

    internal void Undo(DateTimeOffset now)
    {
        if (CarriedOutAt is not { } carriedOut || UndoneAt is not null)
        {
            throw new InvalidOperationException("The category plan cannot be undone.");
        }
        UndoneAt = now > carriedOut ? now : carriedOut;
    }
}

/// <summary>Every category the plan names, and its books before and after by those IDs.</summary>
internal sealed record CategoryPlanContent(
    IReadOnlyList<CategoryPlanCategory> Categories,
    IReadOnlyList<CategoryPlanBook> Books)
{
    // Absent in the plans of 0.3, which moved nothing.
    public IReadOnlyList<CategoryPlanMove> Moves { get; init; } = [];

    // Made and moved ones; a new one under another counts once.
    [JsonIgnore]
    internal int CategoryCount => Categories.Count(category => category.IsNew) +
        Moves.Count(move => !Categories.Any(category => category.Id == move.CategoryId && category.IsNew));

    [JsonIgnore]
    internal int ChangeCount => Books.Count + CategoryCount;
}

// A new category has its ID before it exists.
internal sealed record CategoryPlanCategory(Guid Id, string Name, bool IsNew);

internal sealed record CategoryPlanMove(Guid CategoryId, Guid? Before, Guid? After);

internal sealed record CategoryPlanBook(
    Guid CatalogEntryId,
    IReadOnlyList<Guid> Before,
    IReadOnlyList<Guid> After);
