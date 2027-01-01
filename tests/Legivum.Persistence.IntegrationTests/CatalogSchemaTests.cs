using System.Globalization;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.Catalog;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.Intake;
using Legivum.Modules.Libraries;
using Legivum.Modules.Planning;
using Legivum.Modules.Reading;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed class CatalogSchemaTests
{
    private const string PostgreSqlImage = "postgres:18.4-alpine";
    private const string CatalogBookMigration = "20260813125236_CatalogBookFoundation";

    private static readonly string[] ExpectedCatalogTables =
    [
        "contributor_names",
        "contributors",
        "edition_contributions",
        "edition_identifiers",
        "edition_promotions",
        "editions",
        "library_editions",
        "work_contributions",
        "work_promotions",
        "work_titles",
        "works",
    ];

    private static readonly string[] ExpectedNewIndexes =
    [
        "ix_book_categories_category_library",
        "ix_book_categories_entry_library",
        "ix_categories_parent_library",
        "ix_category_plans_account_id",
        "ix_category_plans_library_id",
        "ix_contributor_names_contributor_scope",
        "ix_contributors_owner_library_id",
        "ix_copies_archived_by_account_id",
        "ix_copies_catalog_entry_library_format",
        "ix_copies_library_created_id_desc",
        "ix_copies_location_library",
        "ix_copies_state_created_id_desc",
        "ix_copy_location_history_copy_moved_desc",
        "ix_copy_location_history_moved_by_account_id",
        "ix_copy_location_history_new_location_library",
        "ix_copy_location_history_previous_location_library",
        "ix_edition_contributions_contributor_scope",
        "ix_edition_contributions_edition_scope",
        "ix_edition_contributions_search_credited_as_trgm",
        "ix_edition_identifiers_edition_scope",
        "ix_edition_identifiers_shared_value",
        "ix_edition_promotions_local_scope",
        "ix_edition_promotions_shared_scope",
        "ix_edition_promotions_work_promotion",
        "ix_editions_owner_library_id",
        "ix_editions_publisher_prefix",
        "ix_editions_search_title_trgm",
        "ix_editions_shared_search_title",
        "ix_editions_work_scope",
        "ix_library_editions_edition_scope_format",
        "ix_library_invitations_issuer_account_id",
        "ix_library_invitations_pending_cursor",
        "ix_locations_created_by_account_id",
        "ix_locations_library_parent_order",
        "ix_locations_parent_library",
        "ix_work_contributions_contributor_scope",
        "ix_work_contributions_search_credited_as_trgm",
        "ix_work_contributions_work_scope",
        "ix_work_promotions_local_scope",
        "ix_work_promotions_shared_scope",
        "ix_work_titles_search_value_trgm",
        "ix_work_titles_work_scope",
        "ix_works_owner_library_id",
        "ux_categories_library_search_name",
        "ux_category_plans_token_hash",
        "ux_contributor_names_contributor_position",
        "ux_contributor_names_preferred",
        "ux_copies_creator_request",
        "ux_edition_contributions_edition_role_position",
        "ux_edition_promotions_shared_edition",
        "ux_library_editions_library_edition",
        "ux_library_invitations_credential_hash",
        "ux_library_invitations_issuer_request",
        "ux_locations_creator_request",
        "ux_work_contributions_work_role_position",
        "ux_work_promotions_shared_work",
        "ux_work_titles_original",
        "ux_work_titles_preferred_language",
        "ux_work_titles_work_kind_position",
    ];

    private static readonly string[] ExpectedNewConstraints =
    [
        "ak_contributors_id_scope_key",
        "ak_copies_id_library_id",
        "ak_editions_id_scope_key",
        "ak_editions_id_scope_key_format",
        "ak_editions_id_scope_key_work_id",
        "ak_library_editions_id_library_id",
        "ak_library_editions_id_library_id_format",
        "ak_work_promotions_local_shared",
        "ak_works_id_scope_key",
        "ck_contributor_names_display_name",
        "ck_contributor_names_language",
        "ck_contributor_names_position",
        "ck_contributor_names_script",
        "ck_contributors_provenance",
        "ck_contributors_scope_owner",
        "ck_contributors_timestamps",
        "ck_copies_acquisition_source",
        "ck_copies_archive_state",
        "ck_copies_binding",
        "ck_copies_catalog_format",
        "ck_copies_condition",
        "ck_copies_fingerprint",
        "ck_copies_format_medium",
        "ck_copies_medium",
        "ck_copies_note",
        "ck_copies_revision",
        "ck_copies_state",
        "ck_copies_timestamps",
        "ck_edition_contributions_credited_as",
        "ck_edition_contributions_position",
        "ck_edition_contributions_role",
        "ck_edition_identifiers_type_value",
        "ck_edition_promotions_scopes",
        "ck_editions_duration",
        "ck_editions_edition_number",
        "ck_editions_format",
        "ck_editions_height",
        "ck_editions_language",
        "ck_editions_page_count",
        "ck_editions_printed_title",
        "ck_editions_provenance",
        "ck_editions_publication_year",
        "ck_editions_publisher",
        "ck_editions_scope_owner",
        "ck_editions_series",
        "ck_editions_statement",
        "ck_editions_subtitle",
        "ck_editions_timestamps",
        "ck_library_editions_revision",
        "ck_library_editions_scope",
        "ck_work_contributions_credited_as",
        "ck_work_contributions_position",
        "ck_work_contributions_role",
        "ck_work_promotions_scopes",
        "ck_work_titles_kind",
        "ck_work_titles_language",
        "ck_work_titles_position",
        "ck_work_titles_value",
        "ck_works_provenance",
        "ck_works_scope_owner",
        "ck_works_timestamps",
        "fk_contributor_names_contributors_contributor_scope",
        "fk_contributors_libraries_owner_library_id",
        "fk_copies_accounts_archived_by_account_id",
        "fk_copies_accounts_created_by_account_id",
        "fk_copies_libraries_library_id",
        "fk_copies_library_editions_catalog_entry_library",
        "fk_copies_library_editions_catalog_entry_library_format",
        "fk_copies_locations_location_library",
        "fk_edition_contributions_contributors_contributor_scope",
        "fk_edition_contributions_editions_edition_scope",
        "fk_edition_identifiers_editions_edition_scope",
        "fk_edition_promotions_editions_local_scope",
        "fk_edition_promotions_editions_shared_scope",
        "fk_edition_promotions_work_promotion",
        "fk_editions_libraries_owner_library_id",
        "fk_editions_works_work_scope",
        "fk_library_editions_editions_edition_scope_format",
        "fk_library_editions_libraries_library_id",
        "fk_work_contributions_contributors_contributor_scope",
        "fk_work_contributions_works_work_scope",
        "fk_work_promotions_works_local_scope",
        "fk_work_promotions_works_shared_scope",
        "fk_work_titles_works_work_scope",
        "fk_works_libraries_owner_library_id",
        "pk_contributor_names",
        "pk_contributors",
        "pk_copies",
        "pk_edition_contributions",
        "pk_edition_identifiers",
        "pk_edition_promotions",
        "pk_editions",
        "pk_library_editions",
        "pk_work_contributions",
        "pk_work_promotions",
        "pk_work_titles",
        "pk_works",
    ];

    [Fact]
    [Trait("Category", "Integration")]
    public async Task FreshMigration_EnforcesCatalogGraphScopeFormatAndNamedMetadata()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using PostgreSqlContainer database = CreateDatabase();
        await database.StartAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);
        await MigrationRunner.RunAsync(services, timeout.Token);

        Assert.Equal(
            ExpectedCatalogTables,
            await ReadStringsAsync(
                connectionString,
                "SELECT table_name FROM information_schema.tables WHERE table_schema = 'catalog' ORDER BY table_name;",
                timeout.Token));
        Assert.Equal(
            ExpectedNewIndexes,
            await ReadStringsAsync(
                connectionString,
                "SELECT indexname FROM pg_indexes WHERE schemaname IN ('catalog', 'libraries') AND (indexname LIKE 'ix_%' OR indexname LIKE 'ux_%') AND indexname NOT IN ('ix_library_memberships_account_cursor', 'ux_libraries_creator_request', 'ux_library_memberships_owner', 'ux_library_change_journal_account_version', 'ix_library_memberships_account_library', 'ix_library_change_journal_expired_removed') ORDER BY indexname;",
                timeout.Token));
        Assert.Equal(
            ExpectedNewConstraints,
            await ReadStringsAsync(
                connectionString,
                """
                SELECT constraint_name
                FROM information_schema.table_constraints
                WHERE (table_schema = 'catalog' OR (table_schema = 'libraries' AND table_name = 'copies'))
                  AND constraint_name ~ '^(ak|ck|fk|pk)_'
                ORDER BY constraint_name;
                """,
                timeout.Token));
        Assert.Equal(
            2,
            await CountAsync(
                connectionString,
                "SELECT count(*) FROM pg_constraint WHERE conname IN ('fk_copies_library_editions_catalog_entry_library', 'fk_copies_library_editions_catalog_entry_library_format') AND confdeltype = 'r';",
                timeout.Token));

        SeedIds ids = await SeedLocalGraphAsync(connectionString, timeout.Token);
        await AssertConstraintAsync(
            connectionString,
            "ck_works_scope_owner",
            "INSERT INTO catalog.works (id,scope,owner_library_id,scope_key,provenance,created_at,updated_at) VALUES (@id,'Library',@library,@wrong,'Manual',NOW(),NOW());",
            timeout.Token,
            ("id", Guid.CreateVersion7()),
            ("library", ids.LibraryA),
            ("wrong", ids.LibraryB));
        await AssertConstraintAsync(
            connectionString,
            "ck_library_editions_scope",
            "INSERT INTO catalog.library_editions (id,library_id,edition_id,edition_scope_key,edition_format,created_at) VALUES (@id,@library,@edition,@scope,'Print',NOW());",
            timeout.Token,
            ("id", Guid.CreateVersion7()),
            ("library", ids.LibraryB),
            ("edition", ids.Edition),
            ("scope", ids.LibraryA));
        await AssertConstraintAsync(
            connectionString,
            "ck_copies_format_medium",
            CopyInsertSql,
            timeout.Token,
            ("id", Guid.CreateVersion7()),
            ("library", ids.LibraryA),
            ("binding", ids.Binding),
            ("format", "Print"),
            ("actor", ids.Account),
            ("request", Guid.NewGuid()),
            ("fingerprint", new byte[32]),
            ("medium", "Digital"));
        await AssertConstraintAsync(
            connectionString,
            "ck_copies_archive_state",
            CopyInsertSql.Replace("'Active'", "'Archived'", StringComparison.Ordinal),
            timeout.Token,
            ("id", Guid.CreateVersion7()),
            ("library", ids.LibraryA),
            ("binding", ids.Binding),
            ("format", "Print"),
            ("actor", ids.Account),
            ("request", Guid.NewGuid()),
            ("fingerprint", new byte[32]),
            ("medium", "Physical"));
        await AssertConstraintAsync(
            connectionString,
            "ck_copies_state",
            CopyInsertSql.Replace("'Active'", "'Deleted'", StringComparison.Ordinal),
            timeout.Token,
            ("id", Guid.CreateVersion7()),
            ("library", ids.LibraryA),
            ("binding", ids.Binding),
            ("format", "Print"),
            ("actor", ids.Account),
            ("request", Guid.NewGuid()),
            ("fingerprint", new byte[32]),
            ("medium", "Physical"));

        Guid rootLocationId = Guid.CreateVersion7();
        await ExecuteAsync(
            connectionString,
            """
            INSERT INTO libraries.locations
                (id,library_id,name,depth,sort_order,created_by_account_id,creation_request_id,request_fingerprint,created_at,updated_at)
            VALUES (@id,@library,'Home',0,0,@actor,@request,@fingerprint,NOW(),NOW());
            """,
            timeout.Token,
            ("id", rootLocationId),
            ("library", ids.LibraryA),
            ("actor", ids.Account),
            ("request", Guid.NewGuid()),
            ("fingerprint", new byte[32]));
        await AssertConstraintAsync(
            connectionString,
            "fk_locations_parent_library",
            """
            INSERT INTO libraries.locations
                (id,library_id,parent_location_id,name,depth,sort_order,created_by_account_id,creation_request_id,request_fingerprint,created_at,updated_at)
            VALUES (@id,@library,@parent,'Foreign shelf',1,0,@actor,@request,@fingerprint,NOW(),NOW());
            """,
            timeout.Token,
            ("id", Guid.CreateVersion7()),
            ("library", ids.LibraryB),
            ("parent", rootLocationId),
            ("actor", ids.Account),
            ("request", Guid.NewGuid()),
            ("fingerprint", new byte[32]));
        await AssertConstraintAsync(
            connectionString,
            "fk_copies_library_editions_catalog_entry_library_format",
            CopyInsertSql,
            timeout.Token,
            ("id", Guid.CreateVersion7()),
            ("library", ids.LibraryA),
            ("binding", ids.Binding),
            ("format", "Audiobook"),
            ("actor", ids.Account),
            ("request", Guid.NewGuid()),
            ("fingerprint", new byte[32]),
            ("medium", "Physical"));
        await AssertConstraintAsync(
            connectionString,
            "ck_edition_identifiers_type_value",
            "INSERT INTO catalog.edition_identifiers (edition_id,type,value,scope_key) VALUES (@edition,'Isbn13','978INVALID000',@scope);",
            timeout.Token,
            ("edition", ids.Edition),
            ("scope", ids.LibraryA));
        await AssertConstraintAsync(
            connectionString,
            "ck_edition_identifiers_type_value",
            "INSERT INTO catalog.edition_identifiers (edition_id,type,value,scope_key) VALUES (@edition,'Isbn13','9770306406151',@scope);",
            timeout.Token,
            ("edition", ids.Edition),
            ("scope", ids.LibraryA));
        await AssertConstraintAsync(
            connectionString,
            "ck_edition_identifiers_type_value",
            "INSERT INTO catalog.edition_identifiers (edition_id,type,value,scope_key) VALUES (@edition,'Isbn10','0306406153',@scope);",
            timeout.Token,
            ("edition", ids.Edition),
            ("scope", ids.LibraryA));
        await AssertConstraintAsync(
            connectionString,
            "ck_edition_identifiers_type_value",
            "INSERT INTO catalog.edition_identifiers (edition_id,type,value,scope_key) VALUES (@edition,'Isbn13','9780306406158',@scope);",
            timeout.Token,
            ("edition", ids.Edition),
            ("scope", ids.LibraryA));
        foreach (string language in new[] { "en--US", "1n", "en-abcdefghi", "EN-us" })
        {
            await AssertConstraintAsync(
                connectionString,
                "ck_work_titles_language",
                "INSERT INTO catalog.work_titles (id,work_id,scope_key,kind,value,language,position) VALUES (gen_random_uuid(),@work,@scope,'Alternative','Invalid language',@language,1);",
                timeout.Token,
                ("work", ids.Work),
                ("scope", ids.LibraryA),
                ("language", language));
        }
        foreach (string language in new[] { "en-a", "en-x", "x", "abcd-abc", "zh-cmn-Hans-CN", "sl-rozaj", "en-a-myext", "x-whatever" })
        {
            await AssertConstraintAsync(
                connectionString,
                "ck_work_titles_language",
                "INSERT INTO catalog.work_titles (id,work_id,scope_key,kind,value,language,position) VALUES (gen_random_uuid(),@work,@scope,'Alternative','Invalid RFC 5646',@language,2);",
                timeout.Token,
                ("work", ids.Work),
                ("scope", ids.LibraryA),
                ("language", language));
        }

        (int successes, int uniqueViolations) = await RunCopyRaceAsync(
            connectionString,
            ids,
            timeout.Token);
        Assert.Equal((1, 1), (successes, uniqueViolations));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CatalogPromotionUpgradeRollbackAndReapply_PreserveTheExistingLocalGraph()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using PostgreSqlContainer database = CreateDatabase();
        await database.StartAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<LegivumDbContext>();
        var migrator = context.Database.GetService<IMigrator>();

        await migrator.MigrateAsync(CatalogBookMigration, timeout.Token);
        SeedIds ids = await SeedLocalGraphAsync(connectionString, timeout.Token);

        await migrator.MigrateAsync(cancellationToken: timeout.Token);
        Assert.Equal(1, await CountAsync(connectionString, "SELECT count(*) FROM catalog.editions WHERE id=@id;", timeout.Token, ("id", ids.Edition)));
        Assert.Equal(1, await CountAsync(connectionString, "SELECT count(*) FROM catalog.library_editions WHERE id=@id;", timeout.Token, ("id", ids.Binding)));
        Assert.Equal(ExpectedCatalogTables, await ReadStringsAsync(connectionString, "SELECT table_name FROM information_schema.tables WHERE table_schema='catalog' ORDER BY table_name;", timeout.Token));

        await migrator.MigrateAsync(CatalogBookMigration, timeout.Token);
        Assert.Equal(1, await CountAsync(connectionString, "SELECT count(*) FROM catalog.editions WHERE id=@id;", timeout.Token, ("id", ids.Edition)));
        Assert.Equal(1, await CountAsync(connectionString, "SELECT count(*) FROM catalog.library_editions WHERE id=@id;", timeout.Token, ("id", ids.Binding)));
        Assert.Equal(0, await CountAsync(connectionString, "SELECT count(*) FROM information_schema.tables WHERE table_schema='catalog' AND table_name IN ('work_promotions','edition_promotions');", timeout.Token));

        await migrator.MigrateAsync(cancellationToken: timeout.Token);
        Assert.Equal(1, await CountAsync(connectionString, "SELECT count(*) FROM catalog.editions WHERE id=@id;", timeout.Token, ("id", ids.Edition)));
        Assert.Equal(1, await CountAsync(connectionString, "SELECT count(*) FROM catalog.library_editions WHERE id=@id;", timeout.Token, ("id", ids.Binding)));
        Assert.Equal(ExpectedCatalogTables.Length, await CountAsync(connectionString, "SELECT count(*) FROM information_schema.tables WHERE table_schema='catalog';", timeout.Token));
    }

    private const string CopyInsertSql =
        "INSERT INTO libraries.copies (id,library_id,catalog_entry_id,catalog_format,created_by_account_id,creation_request_id,request_fingerprint,medium,created_at,updated_at,state) VALUES (@id,@library,@binding,@format,@actor,@request,@fingerprint,@medium,NOW(),NOW(),'Active');";

    private static PostgreSqlContainer CreateDatabase() =>
        new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .Build();

    private static ServiceProvider BuildServices(string connectionString)
    {
        var configuration = new ConfigurationBuilder()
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

    private static async Task<SeedIds> SeedLocalGraphAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        var ids = new SeedIds(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7());
        await SeedLibraryAsync(connectionString, ids.Account, ids.LibraryA, Guid.NewGuid(), cancellationToken);
        await ExecuteAsync(
            connectionString,
            "INSERT INTO libraries.libraries (id,name,created_by_account_id,creation_request_id,created_at,updated_at) VALUES (@id,'Other',@account,@request,NOW(),NOW());",
            cancellationToken,
            ("id", ids.LibraryB),
            ("account", ids.Account),
            ("request", Guid.NewGuid()));
        await ExecuteAsync(
            connectionString,
            """
            INSERT INTO catalog.works (id,scope,owner_library_id,scope_key,provenance,created_at,updated_at)
            VALUES (@work,'Library',@library,@library,'Manual',NOW(),NOW());
            INSERT INTO catalog.work_titles (id,work_id,scope_key,kind,value,language,position)
            VALUES (gen_random_uuid(),@work,@library,'Preferred','Republic','en',0);
            INSERT INTO catalog.editions (id,work_id,scope,owner_library_id,scope_key,provenance,printed_title,format,created_at,updated_at)
            VALUES (@edition,@work,'Library',@library,@library,'Manual','Republic','Print',NOW(),NOW());
            INSERT INTO catalog.library_editions (id,library_id,edition_id,edition_scope_key,edition_format,created_at)
            VALUES (@binding,@library,@edition,@library,'Print',NOW());
            """,
            cancellationToken,
            ("work", ids.Work),
            ("edition", ids.Edition),
            ("binding", ids.Binding),
            ("library", ids.LibraryA));
        return ids;
    }

    private static async Task SeedLibraryAsync(
        string connectionString,
        Guid accountId,
        Guid libraryId,
        Guid requestId,
        CancellationToken cancellationToken)
    {
        await ExecuteAsync(
            connectionString,
            """
            INSERT INTO identity.accounts (id,username,normalized_username,status,is_instance_admin,security_stamp,created_at,updated_at)
            VALUES (@account,'CatalogOwner','CATALOGOWNER','Active',FALSE,gen_random_uuid(),NOW(),NOW());
            INSERT INTO libraries.libraries (id,name,created_by_account_id,creation_request_id,created_at,updated_at)
            VALUES (@library,'Catalog library',@account,@request,NOW(),NOW());
            INSERT INTO libraries.library_memberships (library_id,account_id,role,joined_at)
            VALUES (@library,@account,'Owner',NOW());
            """,
            cancellationToken,
            ("account", accountId),
            ("library", libraryId),
            ("request", requestId));
    }

    private static async Task<(int Successes, int UniqueViolations)> RunCopyRaceAsync(
        string connectionString,
        SeedIds ids,
        CancellationToken cancellationToken)
    {
        Guid requestId = Guid.NewGuid();
        Task<bool>[] attempts =
        [
            TryInsertCopyAsync(connectionString, ids, requestId, cancellationToken),
            TryInsertCopyAsync(connectionString, ids, requestId, cancellationToken),
        ];
        bool[] results = await Task.WhenAll(attempts);
        return (results.Count(value => value), results.Count(value => !value));
    }

    private static async Task<bool> TryInsertCopyAsync(
        string connectionString,
        SeedIds ids,
        Guid requestId,
        CancellationToken cancellationToken)
    {
        try
        {
            await ExecuteAsync(
                connectionString,
                CopyInsertSql,
                cancellationToken,
                ("id", Guid.CreateVersion7()),
                ("library", ids.LibraryA),
                ("binding", ids.Binding),
                ("format", "Print"),
                ("actor", ids.Account),
                ("request", requestId),
                ("fingerprint", new byte[32]),
                ("medium", "Physical"));
            return true;
        }
        catch (PostgresException exception) when (
            exception.SqlState == PostgresErrorCodes.UniqueViolation &&
            exception.ConstraintName == "ux_copies_creator_request")
        {
            return false;
        }
    }

    private static async Task AssertConstraintAsync(
        string connectionString,
        string constraintName,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        PostgresException exception = await Assert.ThrowsAsync<PostgresException>(() =>
            ExecuteAsync(connectionString, sql, cancellationToken, parameters));
        Assert.Equal(constraintName, exception.ConstraintName);
    }

    private static async Task<string[]> ReadStringsAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var values = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            values.Add(reader.GetString(0));
        }
        return [.. values];
    }

    private static async Task<int> CountAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = CreateCommand(sql, connection, parameters);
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
        await using var command = CreateCommand(sql, connection, parameters);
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

    private sealed record SeedIds(
        Guid Account,
        Guid LibraryA,
        Guid LibraryB,
        Guid Work,
        Guid Edition,
        Guid Binding);
}
