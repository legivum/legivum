using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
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

    // The text copy is read by people and models: letters stay letters. What
    // could end a string or open a tag is still escaped.
    private static readonly JsonSerializerOptions TextOptions = CreateTextOptions();

    internal static CallToolResult Ok<T>(string summary, T data)
    {
        JsonElement structured = JsonSerializer.SerializeToElement(data, McpJsonUtilities.DefaultOptions);
        return new CallToolResult
        {
            Content =
            [
                new TextContentBlock { Text = summary },
                new TextContentBlock { Text = JsonSerializer.Serialize(data, TextOptions) },
            ],
            StructuredContent = structured,
        };
    }

    internal static CallToolResult Error(string message) => new()
    {
        IsError = true,
        Content = [new TextContentBlock { Text = message }],
    };

    internal static CallToolResult Refused(ChangeRefusal refusal) => Error(string.Create(
        CultureInfo.InvariantCulture,
        $"Too many changes: {refusal.Limit} {(refusal.IsDaily ? "a day" : "a minute")} are allowed. " +
        $"Nothing was done. Try again in {refusal.RetryAfterSeconds} seconds."));

    internal static CallToolResult NoSuchBook() => Error("The user has no book with this bookId.");

    internal static string Count(int number, string one, string many) =>
        string.Create(CultureInfo.InvariantCulture, $"{number} {(number == 1 ? one : many)}");

    private static JsonSerializerOptions CreateTextOptions()
    {
        var letters = new TextEncoderSettings(UnicodeRanges.All);
        letters.AllowCharacters('\'', '&', '+');
        return new JsonSerializerOptions(McpJsonUtilities.DefaultOptions)
        {
            Encoder = JavaScriptEncoder.Create(letters),
        };
    }

    internal static string? Bounded(string? text) =>
        text is null || text.Length <= MaximumTextLength
            ? text
            : string.Concat(text.AsSpan(0, char.IsHighSurrogate(text[MaximumTextLength - 1])
                ? MaximumTextLength - 1
                : MaximumTextLength), "…");
}
