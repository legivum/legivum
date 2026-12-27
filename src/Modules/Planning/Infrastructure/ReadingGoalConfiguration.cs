using Legivum.Modules.Planning.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Planning.Infrastructure;

internal sealed class ReadingGoalConfiguration : IEntityTypeConfiguration<ReadingGoal>
{
    public void Configure(EntityTypeBuilder<ReadingGoal> builder)
    {
        builder.ToTable("reading_goals", "planning", table =>
        {
            table.HasCheckConstraint(
                "ck_reading_goals_identity",
                "account_id <> '00000000-0000-0000-0000-000000000000'::uuid");
            table.HasCheckConstraint("ck_reading_goals_metric", "metric IN ('FinishedBooks')");
            table.HasCheckConstraint("ck_reading_goals_period", "period IN ('Year')");
            table.HasCheckConstraint("ck_reading_goals_year", "year BETWEEN 1900 AND 9999");
            table.HasCheckConstraint("ck_reading_goals_target", "target BETWEEN 1 AND 1000");
            table.HasCheckConstraint("ck_reading_goals_revision", "revision >= 1");
            table.HasCheckConstraint("ck_reading_goals_timestamps", "created_at <= updated_at");
        });
        builder.HasKey(value => value.Id).HasName("pk_reading_goals");
        builder.Property(value => value.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(value => value.AccountId).HasColumnName("account_id");
        builder.Property(value => value.Metric).HasColumnName("metric").HasMaxLength(24).HasConversion<string>();
        builder.Property(value => value.Period).HasColumnName("period").HasMaxLength(16).HasConversion<string>();
        builder.Property(value => value.Year).HasColumnName("year");
        builder.Property(value => value.Target).HasColumnName("target");
        builder.Property(value => value.Revision).HasColumnName("revision")
            .HasDefaultValue(1L).IsConcurrencyToken();
        builder.Property(value => value.CreatedAt).HasColumnName("created_at");
        builder.Property(value => value.UpdatedAt).HasColumnName("updated_at");
        builder.HasIndex(value => new { value.AccountId, value.Metric, value.Year })
            .IsUnique()
            .HasFilter("period = 'Year'")
            .HasDatabaseName("ux_reading_goals_account_metric_year");
    }
}
