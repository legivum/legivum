using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using OpenIddict.EntityFrameworkCore.Models;

namespace Legivum.Modules.IdentityAccess.Infrastructure;

// The OAuth application, authorization, scope and token lifecycle is owned by
// OpenIddict's Entity Framework Core model. Legivum maps that model into the
// IdentityAccess schema of the single LegivumDbContext instead of writing a
// parallel set of authorization-code or refresh-token tables.
internal static class OpenIddictModelConfiguration
{
    private static readonly Type[] OpenIddictEntities =
    [
        typeof(OpenIddictEntityFrameworkCoreApplication),
        typeof(OpenIddictEntityFrameworkCoreAuthorization),
        typeof(OpenIddictEntityFrameworkCoreScope),
        typeof(OpenIddictEntityFrameworkCoreToken),
    ];

    internal const string Schema = "identity";

    internal static void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.UseOpenIddict();

        modelBuilder.Entity<OpenIddictEntityFrameworkCoreApplication>()
            .ToTable("oauth_applications", Schema);
        modelBuilder.Entity<OpenIddictEntityFrameworkCoreAuthorization>()
            .ToTable("oauth_authorizations", Schema);
        modelBuilder.Entity<OpenIddictEntityFrameworkCoreScope>()
            .ToTable("oauth_scopes", Schema);
        modelBuilder.Entity<OpenIddictEntityFrameworkCoreToken>()
            .ToTable("oauth_tokens", Schema);

        // Every Legivum table uses snake_case identifiers. Applying the same
        // convention to the framework-owned entities keeps one readable schema
        // and keeps generated SQL free of quoted mixed-case identifiers.
        foreach (IMutableEntityType entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (!OpenIddictEntities.Contains(entityType.ClrType))
            {
                continue;
            }

            foreach (IMutableProperty property in entityType.GetProperties())
            {
                property.SetColumnName(ToSnakeCase(property.Name));
            }

            // Constraint identifiers follow the same lower-case convention as
            // the hand-written Legivum tables, so a schema dump reads uniformly.
            foreach (IMutableKey key in entityType.GetKeys())
            {
                key.SetName(Lower(key.GetName()));
            }

            foreach (IMutableIndex index in entityType.GetIndexes())
            {
                index.SetDatabaseName(Lower(index.GetDatabaseName()));
            }

            foreach (IMutableForeignKey foreignKey in entityType.GetForeignKeys())
            {
                foreignKey.SetConstraintName(Lower(foreignKey.GetConstraintName()));
            }
        }
    }

    private static string? Lower(string? name) => name?.ToLowerInvariant();

    internal static string ToSnakeCase(string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(value);
        var builder = new StringBuilder(value.Length + 8);
        for (int index = 0; index < value.Length; index++)
        {
            char current = value[index];
            if (char.IsUpper(current))
            {
                bool boundary = index > 0 &&
                    (!char.IsUpper(value[index - 1]) ||
                        (index + 1 < value.Length && !char.IsUpper(value[index + 1])));
                if (boundary)
                {
                    builder.Append('_');
                }
                builder.Append(char.ToLower(current, CultureInfo.InvariantCulture));
                continue;
            }

            builder.Append(current);
        }

        return builder.ToString();
    }
}
