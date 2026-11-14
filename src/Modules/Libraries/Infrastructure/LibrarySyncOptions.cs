using Microsoft.Extensions.Options;

namespace Legivum.Modules.Libraries.Infrastructure;

internal sealed class LibrarySyncOptions
{
    public int AccessLeaseDays { get; set; } = 30;
    public int CursorLifetimeDays { get; set; } = 30;
    public int RemovedRetentionDays { get; set; } = 35;
}

internal sealed class LibrarySyncOptionsValidator(TimeProvider clock) : IValidateOptions<LibrarySyncOptions>
{
    public ValidateOptionsResult Validate(string? name, LibrarySyncOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.AccessLeaseDays <= 0 || options.CursorLifetimeDays <= 0 ||
            options.RemovedRetentionDays < options.CursorLifetimeDays ||
            !CanRepresent(clock.GetUtcNow(), options))
        {
            return ValidateOptionsResult.Fail(
                "Library sync periods must be positive and representable, and removal retention must cover cursor lifetime.");
        }
        return ValidateOptionsResult.Success;
    }

    private static bool CanRepresent(DateTimeOffset now, LibrarySyncOptions options)
    {
        try
        {
            _ = now.AddDays(options.AccessLeaseDays);
            _ = now.AddDays(options.CursorLifetimeDays);
            _ = now.AddDays(-options.RemovedRetentionDays);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }
}
