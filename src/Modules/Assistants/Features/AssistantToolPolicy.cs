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

// Names the permissions a tool needs, all of them. A tool without it does not exist for any
// caller, so forgetting the attribute closes a tool instead of opening it.
[AttributeUsage(AttributeTargets.Method)]
internal sealed class RequiresPermissionAttribute(params string[] permissions) : Attribute
{
    internal string[] Permissions { get; } = permissions;
}

internal static partial class AssistantToolPolicy
{
    internal static readonly Type[] ToolTypes =
    [
        typeof(BookTools),
        typeof(BookChangeTools),
        typeof(CategoryTools),
        typeof(ReadingTools),
        typeof(ReadingChangeTools),
        typeof(NoteTools),
        typeof(ToReadTools),
    ];

    private static readonly FrozenDictionary<string, string[]> PermissionsByTool = ToolTypes
        .SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.Public))
        .Select(method => (
            Tool: method.GetCustomAttribute<McpServerToolAttribute>(),
            Needs: method.GetCustomAttribute<RequiresPermissionAttribute>()))
        .Where(item => item.Tool?.Name is not null && item.Needs?.Permissions.Length > 0)
        .ToFrozenDictionary(
            item => item.Tool!.Name!,
            item => item.Needs!.Permissions,
            StringComparer.Ordinal);

    internal static bool Allows(AssistantActor actor, string? tool) =>
        tool is not null &&
        PermissionsByTool.TryGetValue(tool, out string[]? permissions) &&
        permissions.All(actor.Can);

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
            if (tool is null || !PermissionsByTool.ContainsKey(tool))
            {
                throw new McpProtocolException("Unknown tool.", McpErrorCode.InvalidParams);
            }
            if (!Allows(actor, tool))
            {
                ToolRefused(logger, tool, actor.CredentialId);
                return ToolResults.Error(
                    "This access does not include the permission for this tool. " +
                    "To allow it, the user has to connect again or create a key that includes it.");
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
        EventId = 7103,
        Level = LogLevel.Error,
        Message = "Assistant tool {Tool} failed for credential {CredentialId}: {ExceptionType}.")]
    private static partial void ToolFailed(
        ILogger logger,
        string tool,
        Guid credentialId,
        string exceptionType);
}
