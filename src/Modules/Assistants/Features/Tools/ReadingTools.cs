using System.ComponentModel;
using System.Globalization;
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
            string.Create(CultureInfo.InvariantCulture, $"{current.Count} open readings."),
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
        "Includes the user's own ratings and books that are no longer in a library. Returns one page; follow nextCursor.")]
    public async Task<CallToolResult> ListHistoryAsync(
        [Description("Only finished or only abandoned readings. Both when left out.")]
        FinishedReadingStatus? status = null,
        [Description("Only readings finished on or after this date (YYYY-MM-DD).")]
        DateOnly? finishedFrom = null,
        [Description("Only readings finished on or before this date (YYYY-MM-DD).")]
        DateOnly? finishedTo = null,
        [Description("Readings per page, 1 to 50.")]
        int limit = 20,
        [Description("nextCursor of the previous page, with the same other arguments.")]
        string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        AccountReadingPage? page = await readings.ListHistoryAsync(
            request.Actor.AccountId,
            new AccountReadingHistoryQuery(status?.ToString(), finishedFrom, finishedTo, limit, cursor),
            cancellationToken);
        return page is null
            ? ToolResults.Error(
                "The request was not valid. limit is 1 to 50, finishedFrom must not be after finishedTo, " +
                "and a cursor works only with the arguments it came from.")
            : ToolResults.Ok(
                string.Create(CultureInfo.InvariantCulture, $"{page.Items.Count} readings.") +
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
            reading.LatestProgress is { } progress
                ? new ReadingProgressData(progress.Value, progress.Unit, progress.OccurredAt)
                : null,
            reading.Stars);
}
