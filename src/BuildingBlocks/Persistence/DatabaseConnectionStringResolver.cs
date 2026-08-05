using System.Text;
using Microsoft.Extensions.Configuration;

namespace Legivum.BuildingBlocks.Persistence;

/// <summary>
/// Resolves the single database connection string from exactly one of the
/// direct <c>ConnectionStrings:Database</c> value or the
/// <c>ConnectionStrings:Database_FILE</c> secret file. Errors never reflect the
/// secret value or the file path so they are safe to log.
/// </summary>
public static class DatabaseConnectionStringResolver
{
    private const string DirectKey = "ConnectionStrings:Database";
    private const string FileKey = "ConnectionStrings:Database_FILE";
    private const int MaxFileBytes = 16 * 1024;

    private const string MissingMessage =
        "The Database connection string is required.";
    private const string ConflictMessage =
        "Configure exactly one of ConnectionStrings:Database or "
            + "ConnectionStrings:Database_FILE.";
    private const string FileInvalidMessage =
        "The Database connection string file is invalid or unreadable.";

    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    public static string Resolve(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var direct = configuration[DirectKey];
        var filePath = configuration[FileKey];

        bool hasDirect = !string.IsNullOrWhiteSpace(direct);
        bool hasFile = !string.IsNullOrWhiteSpace(filePath);

        if (hasDirect && hasFile)
        {
            throw new InvalidOperationException(ConflictMessage);
        }

        if (hasDirect)
        {
            return direct!;
        }

        if (hasFile)
        {
            return ReadFromFile(filePath!);
        }

        throw new InvalidOperationException(MissingMessage);
    }

    private static string ReadFromFile(string filePath)
    {
        if (!Path.IsPathFullyQualified(filePath))
        {
            throw new InvalidOperationException(FileInvalidMessage);
        }

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(filePath);
        }
        catch (Exception exception) when (
            exception is IOException
                or UnauthorizedAccessException
                or NotSupportedException)
        {
            throw new InvalidOperationException(FileInvalidMessage);
        }

        if (bytes.Length > MaxFileBytes)
        {
            throw new InvalidOperationException(FileInvalidMessage);
        }

        var content = bytes.AsSpan();
        if (content.StartsWith(Utf8Bom))
        {
            content = content[Utf8Bom.Length..];
        }

        if (content.IndexOf((byte)0x00) >= 0)
        {
            throw new InvalidOperationException(FileInvalidMessage);
        }

        string decoded;
        try
        {
            decoded = StrictUtf8.GetString(content);
        }
        catch (DecoderFallbackException)
        {
            throw new InvalidOperationException(FileInvalidMessage);
        }

        var value = StripSingleTerminalNewline(decoded);

        // Reject a file that carries no connection string: empty or only
        // whitespace after removing the single terminal newline, or one holding
        // an embedded line break. The value is inspected, never trimmed, so a
        // real connection string that merely contains whitespace is preserved.
        if (string.IsNullOrWhiteSpace(value)
            || value.AsSpan().IndexOfAny('\r', '\n') >= 0)
        {
            throw new InvalidOperationException(FileInvalidMessage);
        }

        return value;
    }

    private static string StripSingleTerminalNewline(string content)
    {
        if (content.EndsWith("\r\n", StringComparison.Ordinal))
        {
            return content[..^2];
        }

        if (content.EndsWith('\n'))
        {
            return content[..^1];
        }

        return content;
    }

    private static ReadOnlySpan<byte> Utf8Bom => [0xEF, 0xBB, 0xBF];
}
