using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Media.Domain;
using Legivum.Modules.Media.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Legivum.Modules.Media.Features.Covers;

internal sealed partial class CoverCleanupWorker(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    IOptions<CoverStorageOptions> options,
    ILogger<CoverCleanupWorker> logger) : BackgroundService
{
    private int _scanOffset;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            if (!options.Value.CleanupEnabled) continue;
            try
            {
                using var budget = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                budget.CancelAfter(TimeSpan.FromSeconds(30));
                await RunOnceAsync(budget.Token);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (OperationCanceledException) { LogBudget(logger); }
            catch (Exception exception)
            {
                LogFailure(logger, exception);
            }
        }
    }

    internal async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LegivumDbContext>();
        var files = scope.ServiceProvider.GetRequiredService<ICoverObjectStore>();
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (!await CoverStorageBarrier.TryAcquireAsync(database, cancellationToken)) return;
        List<CoverObject> retired = await database.Set<CoverObject>()
            .Where(item => item.State == CoverObjectState.PendingDelete)
            .OrderBy(item => item.CreatedAt).ThenBy(item => item.Id)
            .Take(100).ToListAsync(cancellationToken);
        foreach (CoverObject item in retired)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool referenced = await database.Set<BookCover>().AsNoTracking()
                .AnyAsync(cover => cover.ObjectId == item.Id || cover.SpineObjectId == item.Id, cancellationToken);
            if (referenced) throw new InvalidOperationException("A retired cover object is still referenced.");
            files.Delete(item.Id);
            database.Remove(item);
        }
        // A file may have been durably published just before a crashed DB
        // transaction. This sweep runs behind the same barrier as finalize.
        StoredCoverPage page = files.ReadOldFiles(clock.GetUtcNow().AddHours(-24), 100, _scanOffset);
        foreach (StoredCoverFile candidate in page.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool owned = await database.Set<CoverObject>().AsNoTracking()
                .AnyAsync(item => item.Id == candidate.Id, cancellationToken);
            if (!owned) files.Delete(candidate.Id);
        }
        DateTimeOffset expiration = clock.GetUtcNow().AddDays(-30);
        List<CoverOperation> staleOperations = await database.Set<CoverOperation>()
            .Where(operation => operation.CreatedAt < expiration)
            .OrderBy(operation => operation.CreatedAt).Take(100).ToListAsync(cancellationToken);
        database.RemoveRange(staleOperations);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        _scanOffset = page.NextOffset;
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "Cover maintenance exceeded its budget.")]
    private static partial void LogBudget(ILogger logger);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Cover maintenance failed; committed work will retry.")]
    private static partial void LogFailure(ILogger logger, Exception exception);
}
