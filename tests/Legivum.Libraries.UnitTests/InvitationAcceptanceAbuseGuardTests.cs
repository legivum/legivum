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

    [Fact]
    public void RejectionAudit_IsDeduplicatedAndGloballyBounded()
    {
        using var duplicateGuard = new InvitationAcceptanceAbuseGuard(TimeProvider.System);
        for (int attempt = 0; attempt < 12; attempt++)
        {
            using InvitationAbuseLease acquired = duplicateGuard.TryAcquire(
                "bounded-client",
                $"seed-{attempt}");
            Assert.True(acquired.IsAcquired);
        }

        using (InvitationAbuseLease first = duplicateGuard.TryAcquire(
            "bounded-client",
            "duplicate"))
        {
            Assert.False(first.IsAcquired);
            Assert.True(first.ShouldAuditRejection);
        }
        using (InvitationAbuseLease duplicate = duplicateGuard.TryAcquire(
            "bounded-client",
            "duplicate"))
        {
            Assert.False(duplicate.IsAcquired);
            Assert.False(duplicate.ShouldAuditRejection);
        }

        using var budgetGuard = new InvitationAcceptanceAbuseGuard(TimeProvider.System);
        for (int attempt = 0; attempt < 12; attempt++)
        {
            using InvitationAbuseLease acquired = budgetGuard.TryAcquire(
                "budget-client",
                $"budget-seed-{attempt}");
            Assert.True(acquired.IsAcquired);
        }

        int auditable = 0;
        for (int attempt = 0; attempt < 64; attempt++)
        {
            using InvitationAbuseLease rejected = budgetGuard.TryAcquire(
                "budget-client",
                $"unique-{attempt}");
            Assert.False(rejected.IsAcquired);
            if (rejected.ShouldAuditRejection) auditable++;
        }
        Assert.Equal(32, auditable);
    }

    [Fact]
    public void AuditConcurrency_IsBoundedToTwoWrites()
    {
        using var guard = new InvitationAcceptanceAbuseGuard(TimeProvider.System);
        using InvitationAuditLease first = guard.TryAcquireAudit("first");
        using InvitationAuditLease second = guard.TryAcquireAudit("second");
        using InvitationAuditLease third = guard.TryAcquireAudit("third");

        Assert.True(first.IsAcquired);
        Assert.True(second.IsAcquired);
        Assert.False(third.IsAcquired);
    }
}
