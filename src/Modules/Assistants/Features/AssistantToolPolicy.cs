using System.Collections.Frozen;
using System.Diagnostics;
using System.Reflection;
using Legivum.Modules.Assistants.Features.Tools;
using Legivum.Modules.IdentityAccess.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Legivum.Modules.Assistants.Features;

// Names the permission a tool needs. A tool without it does not exist for any
// caller, so forgetting the attribute closes a tool instead of opening it.
[AttributeUsage(AttributeTargets.Method)]
internal sealed class RequiresPermissionAttribute(string permission) : Attribute
{
    internal string Permission { get; } = permission;
}

internal static partial class AssistantToolPolicy
{
    internal static readonly Type[] ToolTypes = [typeof(BookTools), typeof(ReadingTools), typeof(ToReadTools)];

    private static readonly FrozenDictionary<string, string> PermissionByTool = ToolTypes
        .SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.Public))
        .Select(method => (
            Tool: method.GetCustomAttribute<McpServerToolAttribute>(),
            Needs: method.GetCustomAttribute<RequiresPermissionAttribute>()))
        .Where(item => item.Tool?.Name is not null && item.Needs is not null)
        .ToFrozenDictionary(
            item => item.Tool!.Name!,
            item => item.Needs!.Permission,
            StringComparer.Ordinal);

    internal static bool Allows(AssistantActor actor, string? tool) =>
        tool is not null &&
        PermissionByTool.TryGetValue(tool, out string? permission) &&
        actor.Can(permission);

    // A caller sees only the tools it may use.
    internal static McpRequestHandler<ListToolsRequestParams, ListToolsResult> FilterList(
        McpRequestHandler<ListToolsRequestParams, ListToolsResult> next) =>
        async (context, cancellationToken) =>
        {
            AssistantActor actor = ReadActor(context.Services);
            ListToolsResult result = await next(context, cancellationToken);
            result.Tools = [.. result.Tools
                .Where(tool => Allows(actor, tool.Name))
                .OrderBy(tool => tool.Name, StringComparer.Ordinal)];
            // The list depends on the caller, so no shared cache may keep it.
            result.CacheScope = CacheScope.Private;
            result.TimeToLive = TimeSpan.Zero;
            return result;
        };

    // Hiding a tool is a courtesy; this check is the rule.
    internal static McpRequestHandler<CallToolRequestParams, CallToolResult> GuardCall(
        McpRequestHandler<CallToolRequestParams, CallToolResult> next) =>
        async (context, cancellationToken) =>
        {
            AssistantActor actor = ReadActor(context.Services);
            string? tool = context.Params?.Name;
            ILogger logger = context.Services!.GetRequiredService<ILoggerFactory>()
                .CreateLogger("Legivum.Modules.Assistants.Tools");
            if (tool is null || !PermissionByTool.TryGetValue(tool, out string? permission))
            {
                throw new McpProtocolException("Unknown tool.", McpErrorCode.InvalidParams);
            }
            if (!actor.Can(permission))
            {
                ToolRefused(logger, tool, actor.CredentialId);
                return ToolResults.Error(
                    "This access does not include the permission for this tool. " +
                    "To allow it, the user has to connect again or create a key that includes it.");
            }

            if (permission == AssistantPermissions.ListsWrite &&
                !context.Services!.GetRequiredService<AssistantRateLimits>().MayChange(actor.CredentialId))
            {
                ToolLimited(logger, tool, actor.CredentialId);
                return ToolResults.Error(
                    "Too many changes in a short time. Nothing was done. Tell the user, and try again later.");
            }

            long started = Stopwatch.GetTimestamp();
            try
            {
                CallToolResult result = await next(context, cancellationToken);
                long durationMs = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                string outcome = result.IsError is true ? "error" : "ok";
                ToolFinished(logger, tool, actor.CredentialId, outcome, durationMs);
                return result;
            }
            catch (Exception exception) when (exception is not (OperationCanceledException or McpException))
            {
                // Only the type is recorded: a message can carry book data.
                string exceptionType = exception.GetType().Name;
                ToolFailed(logger, tool, actor.CredentialId, exceptionType);
                return ToolResults.Error("Legivum could not answer this request.");
            }
        };

    private static AssistantActor ReadActor(IServiceProvider? services) =>
        services?.GetRequiredService<AssistantRequest>().Actor ??
            throw new InvalidOperationException("The assistant request has no services.");

    [LoggerMessage(
        EventId = 7101,
        Level = LogLevel.Information,
        Message = "Assistant tool {Tool} answered credential {CredentialId}: {Outcome} in {DurationMs} ms.")]
    private static partial void ToolFinished(
        ILogger logger,
        string tool,
        Guid credentialId,
        string outcome,
        long durationMs);

    [LoggerMessage(
        EventId = 7102,
        Level = LogLevel.Information,
        Message = "Assistant tool {Tool} was refused to credential {CredentialId}: missing permission.")]
    private static partial void ToolRefused(ILogger logger, string tool, Guid credentialId);

    [LoggerMessage(
        EventId = 7104,
        Level = LogLevel.Information,
        Message = "Assistant tool {Tool} was refused to credential {CredentialId}: too many changes.")]
    private static partial void ToolLimited(ILogger logger, string tool, Guid credentialId);

    [LoggerMessage(
        EventId = 7103,
        Level = LogLevel.Error,
        Message = "Assistant tool {Tool} failed for credential {CredentialId}: {ExceptionType}.")]
    private static partial void ToolFailed(
        ILogger logger,
        string tool,
        Guid credentialId,
        string exceptionType);
}
