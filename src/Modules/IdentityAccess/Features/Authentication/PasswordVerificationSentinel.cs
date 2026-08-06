using Legivum.Modules.IdentityAccess.Domain;
using Microsoft.AspNetCore.Identity;

namespace Legivum.Modules.IdentityAccess.Features.Authentication;

internal sealed class PasswordVerificationSentinel(
    IPasswordHasher<Account> passwordHasher)
{
    internal string Hash { get; } = passwordHasher.HashPassword(
        null!,
        "legivum-non-account-sentinel");
}
