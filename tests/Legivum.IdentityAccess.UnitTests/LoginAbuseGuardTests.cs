using System.Security.Cryptography;
using Legivum.Modules.IdentityAccess.Features.Authentication;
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
}
