using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Planning.Contracts;
using Legivum.Modules.Planning.Domain;

namespace Legivum.Modules.Planning.Features.ToRead;

internal sealed class AssistantToReadList(ToReadService service) : IAssistantToReadList
{
    public Task<ToReadListResponse> ReadAsync(
        Guid accountId,
        CancellationToken cancellationToken) =>
        service.ReadAsync(accountId, cancellationToken);

    public AssistantToReadOutcome? FindFault(string? title, string? author, string? note) =>
        title is not null && !IsValid(() => PlanningText.Title(title))
            ? AssistantToReadOutcome.TitleInvalid
            : !IsValid(() => PlanningText.Author(author))
                ? AssistantToReadOutcome.AuthorInvalid
                : !IsValid(() => PlanningText.Note(note))
                    ? AssistantToReadOutcome.NoteInvalid
                    : null;

    public async Task<AssistantToReadAnswer> AddAsync(
        AssistantActor actor,
        AddToReadEntryRequest book,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ToReadResult result = await service.AddAsync(
            actor.AccountId,
            Guid.CreateVersion7(),
            book,
            cancellationToken,
            actor);
        // For a new request, Ok means the service found the book on the list.
        return result.Status == ToReadStatus.Ok
            ? Answer(result) with { Outcome = AssistantToReadOutcome.AlreadyListed }
            : Answer(result);
    }

    public async Task<AssistantToReadAnswer> CorrectAsync(
        AssistantActor actor,
        Guid entryId,
        long expectedRevision,
        string? title,
        string? author,
        string? note,
        CancellationToken cancellationToken) =>
        Answer(await service.CorrectAsync(
            actor,
            entryId,
            expectedRevision,
            title,
            author,
            note,
            cancellationToken));

    public async Task<AssistantToReadAnswer> MoveAsync(
        AssistantActor actor,
        Guid entryId,
        MoveToReadEntryRequest move,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        AssistantToReadAnswer answer =
            Answer(await service.MoveAsync(actor.AccountId, entryId, move, cancellationToken, actor));
        // The neighbour is all a move can get wrong.
        return answer.Outcome == AssistantToReadOutcome.Invalid
            ? answer with { Outcome = AssistantToReadOutcome.NeighbourNotFound }
            : answer;
    }

    public async Task<AssistantToReadAnswer> RemoveAsync(
        AssistantActor actor,
        Guid entryId,
        long expectedRevision,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return Answer(await service.RemoveAsync(
            actor.AccountId,
            entryId,
            new RemoveToReadEntryRequest(expectedRevision),
            cancellationToken,
            actor));
    }

    public async Task<AssistantToReadAnswer> PutBackAsync(
        AssistantActor actor,
        Guid entryId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return Answer(await service.PutBackAsync(actor.AccountId, entryId, cancellationToken, actor));
    }

    private static bool IsValid(Func<string?> read)
    {
        try
        {
            read();
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static AssistantToReadAnswer Answer(ToReadResult result) => new(
        result.Status switch
        {
            ToReadStatus.Ok or ToReadStatus.Created => AssistantToReadOutcome.Done,
            ToReadStatus.NotFound => AssistantToReadOutcome.NotFound,
            ToReadStatus.RevisionConflict => AssistantToReadOutcome.Outdated,
            ToReadStatus.StateConflict => AssistantToReadOutcome.KnownBook,
            ToReadStatus.AlreadyListed => AssistantToReadOutcome.AlreadyListed,
            ToReadStatus.ListFull => AssistantToReadOutcome.ListFull,
            _ => AssistantToReadOutcome.Invalid,
        },
        result.HasChanged,
        result.Change?.ListRevision ?? 0,
        result.Change?.Entry);
}
