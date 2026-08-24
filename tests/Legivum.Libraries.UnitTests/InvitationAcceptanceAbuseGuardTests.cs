using Legivum.Modules.Libraries.Features.Invitations;
using Xunit;

namespace Legivum.Libraries.UnitTests;

public sealed class InvitationAcceptanceAbuseGuardTests
{
    [Fact]
    public void TryAcquire_EnforcesClientCredentialAndGlobalBounds()
    {
        using (var credentialGuard = new InvitationAcceptanceAbuseGuard(TimeProvider.System))
        {
            for (int attempt = 0; attempt < 12; attempt++)
            {
                using InvitationAbuseLease lease = credentialGuard.TryAcquire(
                    $"client-{attempt}",
                    "credential-a");
                Assert.True(lease.IsAcquired);
            }
            using InvitationAbuseLease limited = credentialGuard.TryAcquire(
                "client-last",
                "credential-a");
            Assert.False(limited.IsAcquired);
            Assert.Equal(TimeSpan.FromMinutes(1), limited.RetryAfter);
        }

        using (var clientGuard = new InvitationAcceptanceAbuseGuard(TimeProvider.System))
        {
            for (int attempt = 0; attempt < 12; attempt++)
            {
                using InvitationAbuseLease lease = clientGuard.TryAcquire(
                    "one-client",
                    $"credential-{attempt}");
                Assert.True(lease.IsAcquired);
            }
            using InvitationAbuseLease limited = clientGuard.TryAcquire(
                "one-client",
                "credential-last");
            Assert.False(limited.IsAcquired);
        }

        using var concurrencyGuard = new InvitationAcceptanceAbuseGuard(TimeProvider.System);
        InvitationAbuseLease[] leases = Enumerable.Range(0, 8)
            .Select(index => concurrencyGuard.TryAcquire(
                $"concurrent-client-{index}",
                $"concurrent-credential-{index}"))
            .ToArray();
        try
        {
            Assert.All(leases, lease => Assert.True(lease.IsAcquired));
            using InvitationAbuseLease rejected = concurrencyGuard.TryAcquire(
                "ninth-client",
                "ninth-credential");
            Assert.False(rejected.IsAcquired);
        }
        finally
        {
            foreach (InvitationAbuseLease lease in leases)
            {
                lease.Dispose();
            }
        }
    }
}
