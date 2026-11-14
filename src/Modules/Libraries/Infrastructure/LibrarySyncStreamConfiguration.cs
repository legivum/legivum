using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Libraries.Infrastructure;

internal sealed class LibrarySyncStreamConfiguration : IEntityTypeConfiguration<LibrarySyncStream>
{
    public void Configure(EntityTypeBuilder<LibrarySyncStream> builder)
    {
        builder.ToTable("library_sync_stream", "libraries", table =>
        {
            table.HasCheckConstraint("ck_library_sync_stream_singleton", "singleton");
            table.HasCheckConstraint("ck_library_sync_stream_incarnation", "incarnation <> '00000000-0000-0000-0000-000000000000'::uuid");
        });
        builder.HasKey(stream => stream.Singleton).HasName("pk_library_sync_stream");
        builder.Property(stream => stream.Singleton).HasColumnName("singleton").ValueGeneratedNever();
        builder.Property(stream => stream.Incarnation).HasColumnName("incarnation").HasDefaultValueSql("gen_random_uuid()");
    }
}
