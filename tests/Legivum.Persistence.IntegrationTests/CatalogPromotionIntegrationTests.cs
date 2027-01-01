using System.Globalization;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.Catalog;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.Intake;
using Legivum.Modules.Libraries;
using Legivum.Modules.Planning;
using Legivum.Modules.Reading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed class CatalogPromotionIntegrationTests
{
    private const string PostgreSqlImage = "postgres:18.4-alpine";

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ConcurrentPromotion_IsIdempotentAndLeavesNoOrphanSharedGraph()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using PostgreSqlContainer database = new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .Build();
        await database.StartAsync(timeout.Token);
        await using ServiceProvider services = BuildServices(database.GetConnectionString());
        await MigrationRunner.RunAsync(services, timeout.Token);

        Guid accountId = Guid.CreateVersion7();
        Guid libraryId = Guid.CreateVersion7();
        await SeedLibraryAsync(database.GetConnectionString(), accountId, libraryId, timeout.Token);
        CatalogDraftReference local = await CreateLocalBookAsync(services, libraryId, timeout.Token);

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<CatalogPromotionResult>[] attempts =
        [
            PromoteAsync(services, libraryId, local.CatalogEntryId, start.Task, timeout.Token),
            PromoteAsync(services, libraryId, local.CatalogEntryId, start.Task, timeout.Token),
        ];
        start.SetResult();
        CatalogPromotionResult[] results = await Task.WhenAll(attempts);

        Assert.All(results, result => Assert.Contains(
            result.Status,
            new[] { CatalogPromotionStatus.Promoted, CatalogPromotionStatus.AlreadyPromoted }));
        Assert.Equal(results[0].SharedEditionId, results[1].SharedEditionId);
        Assert.Equal(results[0].SharedWorkId, results[1].SharedWorkId);
        Assert.Equal(1, results.Count(result => result.Status == CatalogPromotionStatus.Promoted));
        Assert.Equal(1, await CountAsync(database.GetConnectionString(), "SELECT count(*) FROM catalog.work_promotions;", timeout.Token));
        Assert.Equal(1, await CountAsync(database.GetConnectionString(), "SELECT count(*) FROM catalog.edition_promotions;", timeout.Token));
        Assert.Equal(1, await CountAsync(database.GetConnectionString(), "SELECT count(*) FROM catalog.works WHERE scope='Shared';", timeout.Token));
        Assert.Equal(1, await CountAsync(database.GetConnectionString(), "SELECT count(*) FROM catalog.editions WHERE scope='Shared';", timeout.Token));
        Assert.Equal(1, await CountAsync(database.GetConnectionString(), "SELECT count(*) FROM catalog.work_titles WHERE scope_key='00000000-0000-0000-0000-000000000000' AND value='Republic';", timeout.Token));
        Assert.Equal(1, await CountAsync(database.GetConnectionString(), "SELECT count(*) FROM catalog.edition_identifiers WHERE scope_key='00000000-0000-0000-0000-000000000000' AND value='9780306406157';", timeout.Token));
        Assert.Equal(1, await CountAsync(database.GetConnectionString(), "SELECT count(*) FROM catalog.work_contributions WHERE scope_key='00000000-0000-0000-0000-000000000000' AND credited_as='Plato';", timeout.Token));
        Assert.Equal(1, await CountAsync(database.GetConnectionString(), "SELECT count(*) FROM catalog.edition_contributions WHERE scope_key='00000000-0000-0000-0000-000000000000' AND credited_as='Translator';", timeout.Token));
        Assert.Equal(1, await CountAsync(
            database.GetConnectionString(),
            "SELECT count(*) FROM catalog.library_editions WHERE id=@binding AND edition_id=@edition AND edition_scope_key=@library;",
            timeout.Token,
            ("binding", local.CatalogEntryId.Value),
            ("edition", local.EditionId.Value),
            ("library", libraryId)));
        PostgresException invalidWorkPair = await Assert.ThrowsAsync<PostgresException>(() =>
            ExecuteAsync(
                database.GetConnectionString(),
                "UPDATE catalog.edition_promotions SET local_work_id=@wrong WHERE local_edition_id=@edition;",
                timeout.Token,
                ("wrong", Guid.CreateVersion7()),
                ("edition", local.EditionId.Value)));
        Assert.Equal("fk_edition_promotions_editions_local_scope", invalidWorkPair.ConstraintName);

        Guid targetLibraryId = Guid.CreateVersion7();
        await SeedAdditionalLibraryAsync(
            database.GetConnectionString(),
            accountId,
            targetLibraryId,
            timeout.Token);
        CatalogEditionId sharedEditionId = Assert.IsType<CatalogEditionId>(
            results[0].SharedEditionId);
        await using (AsyncServiceScope invalidScope = services.CreateAsyncScope())
        {
            SharedCatalogBindingReference? invalidBinding = await invalidScope.ServiceProvider
                .GetRequiredService<ISharedCatalogBindingWriter>()
                .StageAsync(
                    new SharedCatalogBindingRequest(targetLibraryId, local.EditionId),
                    timeout.Token);
            Assert.Null(invalidBinding);
        }
        SharedCatalogBindingReference staged = await StageSharedBindingAsync(
            services,
            targetLibraryId,
            sharedEditionId,
            save: true,
            timeout.Token);
        SharedCatalogBindingReference replay = await StageSharedBindingAsync(
            services,
            targetLibraryId,
            sharedEditionId,
            save: false,
            timeout.Token);
        Assert.True(staged.WasStaged);
        Assert.False(replay.WasStaged);
        Assert.Equal(staged.CatalogEntryId, replay.CatalogEntryId);
        Assert.Equal(CatalogEditionFormat.Print, replay.Format);

        CatalogPromotionResult sharedSource = await PromoteDirectAsync(
            services,
            targetLibraryId,
            staged.CatalogEntryId,
            timeout.Token);
        Assert.Equal(CatalogPromotionStatus.SourceNotLocal, sharedSource.Status);
        CatalogPromotionResult missingSource = await PromoteDirectAsync(
            services,
            targetLibraryId,
            new CatalogLibraryEditionId(Guid.CreateVersion7()),
            timeout.Token);
        Assert.Equal(CatalogPromotionStatus.SourceNotFound, missingSource.Status);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task LocalMetadataUpdate_ReplacesGraphAndRejectsConcurrentStaleWrite()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using PostgreSqlContainer database = new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .Build();
        await database.StartAsync(timeout.Token);
        await using ServiceProvider services = BuildServices(database.GetConnectionString());
        await MigrationRunner.RunAsync(services, timeout.Token);

        Guid accountId = Guid.CreateVersion7();
        Guid libraryId = Guid.CreateVersion7();
        await SeedLibraryAsync(database.GetConnectionString(), accountId, libraryId, timeout.Token);
        CatalogDraftReference local = await CreateLocalBookAsync(services, libraryId, timeout.Token);
        var query = new CatalogLocalMetadataQuery(libraryId, local.CatalogEntryId);

        await using (AsyncServiceScope readScope = services.CreateAsyncScope())
        {
            CatalogLocalMetadata initial = Assert.IsType<CatalogLocalMetadata>(
                await readScope.ServiceProvider
                    .GetRequiredService<ICatalogLocalMetadataStore>()
                    .ReadAsync(query, timeout.Token));
            Assert.Equal(1, initial.Revision);
            Assert.Equal("Republic", initial.Title);
            Assert.Equal(["Plato"], initial.Authors);
            Assert.Equal(["Translator"], initial.Translators);
        }

        ManualCatalogDraft replacement = ManualCatalogDraft.Create(
            libraryId,
            "Devlet",
            "tr",
            null,
            null,
            "Yeni çeviri",
            "tr",
            "Yeni Basım",
            "Ankara",
            2025,
            2,
            "İkinci baskı",
            "9780306406157",
            512,
            null,
            ["Platon", "İkinci yazar"],
            [],
            CatalogEditionFormat.Print);
        await using (AsyncServiceScope updateScope = services.CreateAsyncScope())
        {
            CatalogLocalMetadataUpdateResult updated = await updateScope.ServiceProvider
                .GetRequiredService<ICatalogLocalMetadataStore>()
                .UpdateAsync(
                    new CatalogLocalMetadataUpdate(local.CatalogEntryId, 1, replacement),
                    timeout.Token);
            Assert.Equal(CatalogLocalMetadataUpdateStatus.Updated, updated.Status);
            Assert.Equal(2, updated.Revision);
            CatalogLocalMetadata updatedMetadata = Assert.IsType<CatalogLocalMetadata>(
                updated.Metadata);
            Assert.Equal(2, updatedMetadata.Revision);
            Assert.Equal("Devlet", updatedMetadata.Title);
            Assert.Equal("Ankara", updatedMetadata.PublicationPlace);
            Assert.Equal(["Platon", "İkinci yazar"], updatedMetadata.Authors);
        }

        await using AsyncServiceScope firstRaceScope = services.CreateAsyncScope();
        await using AsyncServiceScope secondRaceScope = services.CreateAsyncScope();
        CatalogLocalMetadataUpdate firstRace = new(local.CatalogEntryId, 2, replacement);
        Task<CatalogLocalMetadataUpdateResult> firstRaceTask = firstRaceScope.ServiceProvider
                .GetRequiredService<ICatalogLocalMetadataStore>()
                .UpdateAsync(firstRace, timeout.Token);
        Task<CatalogLocalMetadataUpdateResult> secondRaceTask = secondRaceScope.ServiceProvider
                .GetRequiredService<ICatalogLocalMetadataStore>()
                .UpdateAsync(firstRace, timeout.Token);
        CatalogLocalMetadataUpdateResult[] raceResults = await Task.WhenAll(
            firstRaceTask,
            secondRaceTask);
        Assert.Equal(
            1,
            raceResults.Count(result =>
                result.Status == CatalogLocalMetadataUpdateStatus.Updated));
        Assert.Equal(
            1,
            raceResults.Count(result =>
                result.Status == CatalogLocalMetadataUpdateStatus.RevisionConflict));

        await using AsyncServiceScope finalScope = services.CreateAsyncScope();
        CatalogLocalMetadata final = Assert.IsType<CatalogLocalMetadata>(
            await finalScope.ServiceProvider
                .GetRequiredService<ICatalogLocalMetadataStore>()
                .ReadAsync(query, timeout.Token));
        Assert.Equal(3, final.Revision);
        Assert.Equal("Devlet", final.Title);
        Assert.Null(final.OriginalTitle);
        Assert.Equal(["Platon", "İkinci yazar"], final.Authors);
        Assert.Empty(final.Translators);
        Assert.Equal(0, await CountAsync(
            database.GetConnectionString(),
            "SELECT count(*) FROM catalog.contributors WHERE owner_library_id=@library AND id NOT IN (SELECT contributor_id FROM catalog.work_contributions UNION SELECT contributor_id FROM catalog.edition_contributions);",
            timeout.Token,
            ("library", libraryId)));
    }

    private static ServiceProvider BuildServices(string connectionString)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Database"] = connectionString,
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLegivumPersistence(configuration);
        services.AddIdentityAccessModule();
        services.AddCatalogModule();
        services.AddLibrariesModule();
        services.AddReadingModule();
        services.AddPlanningModule();
        services.AddIntakePersistence();
        services.AddSyncModule();
        services.AddMediaModule();
        return services.BuildServiceProvider();
    }

    private static async Task<CatalogDraftReference> CreateLocalBookAsync(
        IServiceProvider services,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        var writer = scope.ServiceProvider.GetRequiredService<ICatalogDraftWriter>();
        var database = scope.ServiceProvider.GetRequiredService<LegivumDbContext>();
        ManualCatalogDraft draft = ManualCatalogDraft.Create(
            libraryId,
            "Republic",
            "en",
            "Politeia",
            "grc",
            "A dialogue",
            "en",
            "Legivum Press",
            "London",
            2026,
            1,
            "First edition",
            "9780306406157",
            416,
            null,
            ["Plato"],
            ["Translator"],
            CatalogEditionFormat.Print);
        CatalogDraftReference result = writer.StageManualDraft(draft);
        await database.SaveChangesAsync(cancellationToken);
        return result;
    }

    private static async Task<CatalogPromotionResult> PromoteAsync(
        IServiceProvider services,
        Guid libraryId,
        CatalogLibraryEditionId entryId,
        Task start,
        CancellationToken cancellationToken)
    {
        await start;
        return await PromoteDirectAsync(services, libraryId, entryId, cancellationToken);
    }

    private static async Task<CatalogPromotionResult> PromoteDirectAsync(
        IServiceProvider services,
        Guid libraryId,
        CatalogLibraryEditionId entryId,
        CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ICatalogPromotionService>()
            .PromoteAsync(new CatalogPromotionRequest(libraryId, entryId), cancellationToken);
    }

    private static async Task<SharedCatalogBindingReference> StageSharedBindingAsync(
        IServiceProvider services,
        Guid libraryId,
        CatalogEditionId editionId,
        bool save,
        CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        SharedCatalogBindingReference result = Assert.IsType<SharedCatalogBindingReference>(
            await scope.ServiceProvider.GetRequiredService<ISharedCatalogBindingWriter>()
                .StageAsync(new SharedCatalogBindingRequest(libraryId, editionId), cancellationToken));
        if (save)
        {
            await scope.ServiceProvider.GetRequiredService<LegivumDbContext>()
                .SaveChangesAsync(cancellationToken);
        }
        return result;
    }

    private static async Task SeedLibraryAsync(
        string connectionString,
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        await ExecuteAsync(
            connectionString,
            """
            INSERT INTO identity.accounts (id,username,normalized_username,status,is_instance_admin,security_stamp,created_at,updated_at)
            VALUES (@account,'CatalogOwner','CATALOGOWNER','Active',TRUE,gen_random_uuid(),NOW(),NOW());
            INSERT INTO libraries.libraries (id,name,created_by_account_id,creation_request_id,created_at,updated_at)
            VALUES (@library,'Catalog library',@account,gen_random_uuid(),NOW(),NOW());
            INSERT INTO libraries.library_memberships (library_id,account_id,role,joined_at)
            VALUES (@library,@account,'Owner',NOW());
            """,
            cancellationToken,
            ("account", accountId),
            ("library", libraryId));
    }

    private static Task SeedAdditionalLibraryAsync(
        string connectionString,
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            connectionString,
            """
            INSERT INTO libraries.libraries (id,name,created_by_account_id,creation_request_id,created_at,updated_at)
            VALUES (@library,'Target library',@account,gen_random_uuid(),NOW(),NOW());
            INSERT INTO libraries.library_memberships (library_id,account_id,role,joined_at)
            VALUES (@library,@account,'Owner',NOW());
            """,
            cancellationToken,
            ("account", accountId),
            ("library", libraryId));

    private static async Task<int> CountAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using NpgsqlCommand command = CreateCommand(sql, connection, parameters);
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    private static async Task ExecuteAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using NpgsqlCommand command = CreateCommand(sql, connection, parameters);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static NpgsqlCommand CreateCommand(
        string sql,
        NpgsqlConnection connection,
        IEnumerable<(string Name, object Value)> parameters)
    {
        var command = new NpgsqlCommand(sql, connection);
        foreach ((string name, object value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }
        return command;
    }
}
