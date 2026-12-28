using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;

namespace Legivum.Modules.IdentityAccess.Features.SetupCodes;

/// <summary>
/// The file the owner of a home server opens with its file manager. Only
/// somebody who may read the folders of the server can read it, which is what
/// shows that they may create the first account.
/// </summary>
internal sealed partial class SetupCodeFile(string path)
{
    internal const string ConfigurationKey = "LEGIVUM_SETUP_CODE_FILE";

    internal static string? PathFrom(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        string? value = configuration[ConfigurationKey];
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return Path.IsPathFullyQualified(value)
            ? value
            : throw new InvalidOperationException("The path of the setup code file must be absolute.");
    }

    internal async Task<string?> ReadCodeAsync(CancellationToken cancellationToken)
    {
        try
        {
            string content = await File.ReadAllTextAsync(path, cancellationToken);
            Match match = CodeLine().Match(content);
            return match.Success ? match.Value : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    internal async Task WriteAsync(string code, CancellationToken cancellationToken)
    {
        string text =
            $"""
            Legivum

            Setup code / Kurulum kodu:

            {code}

            Type it on the page that creates the first account. It works once.
            İlk hesabı açan sayfaya yaz. Bir kez kullanılır.

            """;
        string draft = path + ".new";
        File.Delete(draft);
        FileStreamOptions options = new()
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        await using (var writer = new StreamWriter(draft, options))
        {
            await writer.WriteAsync(text.AsMemory(), cancellationToken);
        }

        File.Move(draft, path, overwrite: true);
    }

    internal void Delete() => File.Delete(path);

    [GeneratedRegex(
        "^[2-9A-HJKMNP-Z]{5}(-[2-9A-HJKMNP-Z]{5}){3}\\r?$",
        RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex CodeLine();
}
