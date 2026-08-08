using System.Security.Cryptography;
using Legivum.Modules.IdentityAccess.Features.Authentication;
using Legivum.Modules.IdentityAccess.Features.SetupCompletion;
using Xunit;

namespace Legivum.IdentityAccess.UnitTests;

public sealed class LoginAbuseGuardTests
{
    [Fact]
    public void Acquire_EnforcesSubjectWindowAndGlobalConcurrency()
    {
        using var guard = new LoginAbuseGuard(TimeProvider.System);
        byte[] subject = SHA256.HashData("subject"u8);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            using LoginAttemptLease lease = guard.Acquire(subject, "client");
            Assert.True(lease.IsAcquired);
        }
        using LoginAttemptLease subjectRejected = guard.Acquire(subject, "client");
        Assert.False(subjectRejected.IsAcquired);
        using (LoginAttemptLease differentClient = guard.Acquire(subject, "other-client"))
        {
            Assert.True(differentClient.IsAcquired);
        }

        var heldLeases = new List<LoginAttemptLease>();
        try
        {
            for (var attempt = 0; attempt < 8; attempt++)
            {
                byte[] distinctSubject = SHA256.HashData(BitConverter.GetBytes(attempt));
                LoginAttemptLease lease = guard.Acquire(distinctSubject, "client");
                Assert.True(lease.IsAcquired);
                heldLeases.Add(lease);
            }

            byte[] overflowSubject = SHA256.HashData("overflow"u8);
            using LoginAttemptLease concurrencyRejected = guard.Acquire(
                overflowSubject,
                "client");
            Assert.False(concurrencyRejected.IsAcquired);
        }
        finally
        {
            foreach (LoginAttemptLease lease in heldLeases)
            {
                lease.Dispose();
            }
        }
    }

    [Fact]
    public void SetupGuard_UsesOneSetupSubjectAndReleasesTheGlobalBudget()
    {
        using var guard = new SetupCompletionAbuseGuard(TimeProvider.System);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            using SetupCompletionAttemptLease lease = guard.Acquire("safe-client");
            Assert.True(lease.IsAcquired);
        }

        using SetupCompletionAttemptLease rejected = guard.Acquire("safe-client");
        Assert.False(rejected.IsAcquired);
        using (SetupCompletionAttemptLease otherClient = guard.Acquire("other-safe-client"))
        {
            Assert.True(otherClient.IsAcquired);
        }

        var held = new List<SetupCompletionAttemptLease>();
        try
        {
            for (var attempt = 0; attempt < 8; attempt++)
            {
                SetupCompletionAttemptLease lease = guard.Acquire($"client-{attempt}");
                Assert.True(lease.IsAcquired);
                held.Add(lease);
            }

            using SetupCompletionAttemptLease overflow = guard.Acquire("overflow-client");
            Assert.False(overflow.IsAcquired);
        }
        finally
        {
            foreach (SetupCompletionAttemptLease lease in held)
            {
                lease.Dispose();
            }
        }

        using SetupCompletionAttemptLease recovered = guard.Acquire("recovered-client");
        Assert.True(recovered.IsAcquired);
    }
}
