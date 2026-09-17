using System.Text;

namespace Legivum.Modules.Intake.Infrastructure;

internal sealed class GoogleBooksOptions
{
    internal const string SectionName = "Intake:GoogleBooks";
    internal const string InvalidCredentialMessage =
        "The Google Books API key file is invalid or unreadable.";
    private const int MaximumApiKeyBytes = 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public bool Enabled { get; init; }
    public string? ApiKeyFile { get; init; }

    internal static GoogleBooksCredential ResolveCredential(GoogleBooksOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!options.Enabled)
        {
            return GoogleBooksCredential.Disabled;
        }
        if (string.IsNullOrWhiteSpace(options.ApiKeyFile) ||
            !Path.IsPathFullyQualified(options.ApiKeyFile))
        {
            throw new InvalidOperationException(InvalidCredentialMessage);
        }

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(options.ApiKeyFile);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new InvalidOperationException(InvalidCredentialMessage);
        }
        if (bytes.Length is 0 or > MaximumApiKeyBytes || bytes.Contains((byte)0))
        {
            throw new InvalidOperationException(InvalidCredentialMessage);
        }

        string value;
        try
        {
            ReadOnlySpan<byte> content = bytes;
            if (content.StartsWith(Utf8Bom))
            {
                content = content[Utf8Bom.Length..];
            }
            value = StrictUtf8.GetString(content);
        }
        catch (DecoderFallbackException)
        {
            throw new InvalidOperationException(InvalidCredentialMessage);
        }
        if (value.EndsWith("\r\n", StringComparison.Ordinal))
        {
            value = value[..^2];
        }
        else if (value.EndsWith('\n'))
        {
            value = value[..^1];
        }
        if (string.IsNullOrWhiteSpace(value) ||
            value.Any(char.IsWhiteSpace) ||
            value.Any(char.IsControl))
        {
            throw new InvalidOperationException(InvalidCredentialMessage);
        }
        return new GoogleBooksCredential(value);
    }

    private static ReadOnlySpan<byte> Utf8Bom => [0xEF, 0xBB, 0xBF];
}

internal sealed record GoogleBooksCredential(string? Value)
{
    internal static GoogleBooksCredential Disabled { get; } = new((string?)null);
}
