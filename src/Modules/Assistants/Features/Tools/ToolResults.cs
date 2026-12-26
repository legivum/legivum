using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace Legivum.Modules.Assistants.Features.Tools;

// A result keeps what Legivum says apart from what a book says. The summary is
// written by Legivum and never quotes a title or a note; those travel only as
// values of the structured data. The same data follows as text for clients
// that do not read structured content.
internal static class ToolResults
{
    private const int MaximumTextLength = 2_000;

    internal static CallToolResult Ok<T>(string summary, T data)
    {
        JsonElement structured = JsonSerializer.SerializeToElement(data, McpJsonUtilities.DefaultOptions);
        return new CallToolResult
        {
            Content =
            [
                new TextContentBlock { Text = summary },
                new TextContentBlock { Text = structured.GetRawText() },
            ],
            StructuredContent = structured,
        };
    }

    internal static CallToolResult Error(string message) => new()
    {
        IsError = true,
        Content = [new TextContentBlock { Text = message }],
    };

    internal static string? Bounded(string? text) =>
        text is null || text.Length <= MaximumTextLength
            ? text
            : string.Concat(text.AsSpan(0, char.IsHighSurrogate(text[MaximumTextLength - 1])
                ? MaximumTextLength - 1
                : MaximumTextLength), "…");
}
