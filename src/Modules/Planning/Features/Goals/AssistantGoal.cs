using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Planning.Contracts;
using Legivum.Modules.Planning.Domain;

namespace Legivum.Modules.Planning.Features.Goals;

internal sealed class AssistantGoal(
    LegivumDbContext database,
    YearlyGoalService goals,
    IAssistantAuditRecorder audit,
    TimeProvider timeProvider) : IAssistantGoal
{
    public async Task<AssistantGoalAnswer> SetAsync(
        AssistantActor actor,
        int? year,
        int targetBooks,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        int wanted = year ?? timeProvider.GetUtcNow().Year;
        if (!ReadingGoal.IsValidTarget(targetBooks))
        {
            return new(AssistantGoalOutcome.TargetInvalid);
        }
        YearlyGoalResponse? before = (await goals.ReadAsync(actor.AccountId, wanted, cancellationToken)).Goal;
        if (before is null)
        {
            return new(AssistantGoalOutcome.YearInvalid);
        }
        if (before.TargetBooks == targetBooks)
        {
            return new(AssistantGoalOutcome.Unchanged, before, before.TargetBooks);
        }

        // Stored by the same save as the goal, or not at all.
        database.ChangeTracker.Clear();
        audit.RecordDataChange(actor, AssistantDataChange.GoalSet);
        YearlyGoalResult result = await goals.SetAsync(
            actor.AccountId,
            wanted,
            new SetYearlyGoalRequest(targetBooks, before.Revision),
            cancellationToken);
        database.ChangeTracker.Clear();
        return result.Goal is { } goal
            ? new(AssistantGoalOutcome.Done, goal, before.TargetBooks)
            : new(AssistantGoalOutcome.Outdated);
    }
}
