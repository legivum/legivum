using System.Text;

namespace Legivum.Modules.IdentityAccess.Domain;

internal sealed class Account
{
    private const int MinimumUsernameLength = 3;
    private const int MaximumUsernameLength = 64;

    private Account()
    {
    }

    private Account(
        string username,
        string normalizedUsername,
        bool isInstanceAdmin,
        DateTimeOffset now)
    {
        Id = Guid.CreateVersion7();
        Username = username;
        NormalizedUsername = normalizedUsername;
        Status = AccountStatus.Active;
        IsInstanceAdmin = isInstanceAdmin;
        SecurityStamp = Guid.NewGuid();
        CreatedAt = now;
        UpdatedAt = now;
    }

    internal Guid Id { get; private set; }

    internal string Username { get; private set; } = string.Empty;

    internal string NormalizedUsername { get; private set; } = string.Empty;

    internal AccountStatus Status { get; private set; }

    internal bool IsInstanceAdmin { get; private set; }

    internal Guid SecurityStamp { get; private set; }

    internal DateTimeOffset CreatedAt { get; private set; }

    internal DateTimeOffset UpdatedAt { get; private set; }

    internal static Account CreateAdministrator(
        string username,
        DateTimeOffset now)
    {
        if (now.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Timestamp must use UTC.", nameof(now));
        }

        if (!TryNormalizeUsername(username, out string display, out string normalized))
        {
            throw new ArgumentException(
                $"Username must contain between {MinimumUsernameLength} and {MaximumUsernameLength} characters.",
                nameof(username));
        }

        return new Account(display, normalized, isInstanceAdmin: true, now);
    }

    internal static Account CreateMember(
        string username,
        DateTimeOffset now)
    {
        if (now.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Timestamp must use UTC.", nameof(now));
        }
        if (!TryNormalizeUsername(username, out string display, out string normalized))
        {
            throw new ArgumentException(
                $"Username must contain between {MinimumUsernameLength} and {MaximumUsernameLength} characters.",
                nameof(username));
        }

        return new Account(display, normalized, isInstanceAdmin: false, now);
    }

    // Ends every session: each session records the stamp it was created under
    // and is accepted only while that still matches.
    internal void RotateSecurityStamp(DateTimeOffset now)
    {
        if (now.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Timestamp must use UTC.", nameof(now));
        }

        SecurityStamp = Guid.NewGuid();
        UpdatedAt = now;
    }

    internal static bool TryNormalizeUsername(
        string? username,
        out string display,
        out string normalized)
    {
        try
        {
            display = (username ?? string.Empty)
                .Trim()
                .Normalize(NormalizationForm.FormKC);
        }
        catch (ArgumentException)
        {
            display = string.Empty;
        }

        normalized = display.ToUpperInvariant();
        return display.Length is >= MinimumUsernameLength and <= MaximumUsernameLength;
    }
}

internal enum AccountStatus
{
    Active,
    Disabled,
}
