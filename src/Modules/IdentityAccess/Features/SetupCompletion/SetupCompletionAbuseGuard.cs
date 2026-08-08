using System.Security.Cryptography;
using Legivum.Modules.IdentityAccess.Features.Authentication;

namespace Legivum.Modules.IdentityAccess.Features.SetupCompletion;

internal sealed class SetupCompletionAbuseGuard(TimeProvider timeProvider) : IDisposable
{
    private static readonly byte[] SetupSubjectDigest =
        SHA256.HashData("first-administrator-setup"u8);
    private readonly LoginAbuseGuard _budget = new(timeProvider);

    internal SetupCompletionAttemptLease Acquire(string clientPartition) =>
        new(_budget.Acquire(SetupSubjectDigest, clientPartition));

    public void Dispose() => _budget.Dispose();
}

internal sealed class SetupCompletionAttemptLease(LoginAttemptLease lease) : IDisposable
{
    internal bool IsAcquired => lease.IsAcquired;

    public void Dispose() => lease.Dispose();
}
