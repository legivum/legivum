using Microsoft.EntityFrameworkCore;
using Npgsql;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Legivum.BuildingBlocks.Persistence;

internal static class PersistenceOptions
{
    internal const string HistorySchema = "operations";
    internal const string HistoryTable = "__EFMigrationsHistory";

    internal static void Configure(
        DbContextOptionsBuilder options,
        NpgsqlDataSource dataSource)
    {
        options.UseNpgsql(dataSource, ConfigureProvider);
    }

    internal static void Configure(
        DbContextOptionsBuilder options,
        string connectionString)
    {
        options.UseNpgsql(connectionString, ConfigureProvider);
    }

    private static void ConfigureProvider(
        NpgsqlDbContextOptionsBuilder providerOptions)
    {
        providerOptions.MigrationsAssembly(
            typeof(LegivumDbContext).Assembly.FullName);
        providerOptions.MigrationsHistoryTable(HistoryTable, HistorySchema);
    }
}
