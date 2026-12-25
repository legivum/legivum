using Legivum.Modules.Planning.Domain;
using Legivum.Modules.Reading.Contracts;

namespace Legivum.Modules.Planning.Features.ToRead;

// A finished book leaves the list in the same transaction as the reading.
internal sealed class FinishedBookHandler(ToReadStore store) : IReadingCompletionHandler
{
    public async Task StageAsync(ReadingCompleted completed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(completed);
        await store.LockAsync(completed.AccountId, cancellationToken);
        BookList? list = await store.LoadAsync(completed.AccountId, null, cancellationToken);
        if (list?.FindWork(completed.WorkId) is BookListEntry entry)
        {
            list.TakeOff(
                entry,
                TakenOffReason.Finished,
                completed.AttemptId,
                completed.OccurredAt);
        }
    }
}
