using Legivum.Modules.IdentityAccess.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.IdentityAccess.Infrastructure;

internal sealed class InstanceSetupConfiguration : IEntityTypeConfiguration<InstanceSetup>
{
    public void Configure(EntityTypeBuilder<InstanceSetup> builder)
    {
        builder.ToTable("instance_setup", "identity", table =>
        {
            table.HasCheckConstraint("ck_instance_setup_singleton", "id = 1");
            table.HasCheckConstraint("ck_instance_setup_generation", "generation >= 0");
            table.HasCheckConstraint(
                "ck_instance_setup_credential",
                "(credential_hash IS NULL AND credential_version IS NULL AND credential_expires_at IS NULL) OR " +
                "(octet_length(credential_hash) = 32 AND credential_version > 0 AND credential_expires_at IS NOT NULL)");
            table.HasCheckConstraint(
                "ck_instance_setup_completion",
                "(status = 'Pending' AND completed_at IS NULL AND completed_by_account_id IS NULL) OR " +
                "(status = 'Completed' AND completed_at IS NOT NULL AND completed_by_account_id IS NOT NULL)");
        });
        builder.HasKey(setup => setup.Id)
            .HasName("pk_instance_setup");
        builder.Property(setup => setup.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();
        builder.Property(setup => setup.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();
        builder.Property(setup => setup.CredentialHash)
            .HasColumnName("credential_hash");
        builder.Property(setup => setup.CredentialVersion)
            .HasColumnName("credential_version");
        builder.Property(setup => setup.CredentialExpiresAt)
            .HasColumnName("credential_expires_at");
        builder.Property(setup => setup.Generation)
            .HasColumnName("generation");
        builder.Property(setup => setup.CompletedAt)
            .HasColumnName("completed_at");
        builder.Property(setup => setup.CompletedByAccountId)
            .HasColumnName("completed_by_account_id");
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(setup => setup.CompletedByAccountId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_instance_setup_accounts_completed_by_account_id");
        builder.HasIndex(setup => setup.CompletedByAccountId)
            .HasDatabaseName("ix_instance_setup_completed_by_account_id");
        builder.HasData(new
        {
            Id = InstanceSetup.SingletonId,
            Status = SetupStatus.Pending,
            Generation = 0L,
        });
    }
}
