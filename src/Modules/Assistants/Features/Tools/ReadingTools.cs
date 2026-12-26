using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Reading.Contracts;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Legivum.Modules.Assistants.Features.Tools;

internal sealed class ReadingTools(
    AssistantRequest request,
    IAccountReadingReader readings)
{
    [McpServerTool(
        Name = "list_current_reading",
        Title = "What I am reading",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(CurrentReadingData))]
    [RequiresPermission(AssistantPermissions.ReadingRead)]
    [Description("Lists the books the user is reading now or has paused, with the latest progress.")]
    public async Task<CallToolResult> ListCurrentAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<AccountReading> current = await readings.ListCurrentAsync(
            request.Actor.AccountId,
            cancellationToken);
        return ToolResults.Ok(
            ToolResults.Count(current.Count, "open reading.", "open readings."),
            new CurrentReadingData([.. current.Select(ToData)]));
    }

    [McpServerTool(
        Name = "list_reading_history",
        Title = "What I have read",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(ReadingHistoryData))]
    [RequiresPermission(AssistantPermissions.ReadingRead)]
    [Description(
        "Lists the books the user finished or gave up, the latest finish date first. " +
        "Readings with an unknown finish date come last. " +
        "Includes the user's own ratings and books that are no longer in a library. Returns one page; follow nextCursor.")]
    public async Task<CallToolResult> ListHistoryAsync(
        [Description("Only finished or only abandoned readings. Both when left out.")]
        FinishedReadingStatus? status = null,
        [Description("Only readings finished on or after this date (YYYY-MM-DD). Leaves out unknown dates, and a finishedYear that is not wholly in the range.")]
        DateOnly? finishedFrom = null,
        [Description("Only readings finished on or before this date (YYYY-MM-DD). Leaves out the same readings as finishedFrom.")]
        DateOnly? finishedTo = null,
        [Range(1, 50)]
        [Description("Readings per page, 1 to 50.")]
        int limit = 20,
        [Description("nextCursor of the previous page, with the same other arguments.")]
        string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 50)
        {
            return ToolResults.Error("limit is 1 to 50.");
        }
        if (finishedFrom > finishedTo)
        {
            return ToolResults.Error("finishedFrom must not be after finishedTo.");
        }

        AccountReadingPage? page = await readings.ListHistoryAsync(
            request.Actor.AccountId,
            new AccountReadingHistoryQuery(status?.ToString(), finishedFrom, finishedTo, limit, cursor),
            cancellationToken);
        return page is null
            ? ToolResults.Error(
                "cursor is not valid. It works only with the arguments it came from.")
            : ToolResults.Ok(
                ToolResults.Count(page.Items.Count, "reading.", "readings.") +
                    (page.NextCursor is null ? string.Empty : " More are available."),
                new ReadingHistoryData([.. page.Items.Select(ToData)], page.NextCursor));
    }

    internal static ReadingData ToData(AccountReading reading) =>
        new(
            reading.CopyId,
            reading.Title,
            reading.Authors,
            reading.Status,
            reading.StartedOn,
            reading.FinishedOn,
            reading.FinishedYear,
            reading.LatestProgress is { } progress
                ? new ReadingProgressData(progress.Value, progress.Unit, progress.OccurredAt)
                : null,
            reading.Stars);
}
