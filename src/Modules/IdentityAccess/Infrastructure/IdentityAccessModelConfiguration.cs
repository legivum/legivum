using Legivum.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.IdentityAccess.Infrastructure;

internal sealed class IdentityAccessModelConfiguration : ILegivumModelConfiguration
{
    public int Order => 100;

    public void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfiguration(new AccountConfiguration());
        modelBuilder.ApplyConfiguration(new LocalCredentialConfiguration());
        modelBuilder.ApplyConfiguration(new InstanceSetupConfiguration());
        modelBuilder.ApplyConfiguration(new PasswordResetConfiguration());
        modelBuilder.ApplyConfiguration(new WebSessionConfiguration());
        modelBuilder.ApplyConfiguration(new AccessKeyConfiguration());
        modelBuilder.ApplyConfiguration(new AssistantConnectionConfiguration());
        modelBuilder.ApplyConfiguration(new SecurityAuditEventConfiguration());
        modelBuilder.ApplyConfiguration(new TokenProtectionKeySetConfiguration());
        OpenIddictModelConfiguration.Configure(modelBuilder);
    }
}
