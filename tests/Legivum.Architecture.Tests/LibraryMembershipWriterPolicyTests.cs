using Legivum.Architecture.Tests.Policy;

namespace Legivum.Architecture.Tests;

public sealed class LibraryMembershipWriterPolicyTests
{
    private const string FeaturePath =
        "src/Modules/Libraries/Features/Members/BypassService.cs";

    [Theory]
    [InlineData("database.Add(membership);")]
    [InlineData("database.Update(membership);")]
    [InlineData("database.Remove(membership);")]
    [InlineData("database.RemoveRange(membership);")]
    [InlineData("database.Entry(membership).State = EntityState.Deleted;")]
    public void Policy_WhenTypedMembershipMutationBypassesWriter_ReportsViolation(
        string statement)
    {
        SourceFile source = MembershipFeature(statement);

        IReadOnlyList<ArchitectureViolation> violations =
            CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(
            violations,
            violation => violation.RuleId == RuleIds.LibraryMembershipMutationBoundary);
    }

    [Theory]
    [InlineData("database.Set<LibraryMembership>().ExecuteDeleteAsync();")]
    [InlineData("database.Set<LibraryMembership>().ExecuteUpdateAsync(setters => setters.SetProperty(value => value.Role, LibraryRole.Viewer));")]
    public void Policy_WhenBulkMembershipMutationBypassesWriter_ReportsViolation(
        string statement)
    {
        SourceFile source = MembershipFeature(statement);

        IReadOnlyList<ArchitectureViolation> violations =
            CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(
            violations,
            violation => violation.RuleId == RuleIds.LibraryMembershipMutationBoundary);
    }

    [Theory]
    [InlineData("DbSet<LibraryMembership> memberships = database.Set<LibraryMembership>(); memberships.ExecuteDeleteAsync();")]
    [InlineData("var memberships = database.Set<LibraryMembership>(); memberships.ExecuteDeleteAsync();")]
    [InlineData("IQueryable<LibraryMembership> memberships = database.Set<LibraryMembership>(); memberships.ExecuteUpdateAsync(setters => setters.SetProperty(value => value.Role, LibraryRole.Viewer));")]
    [InlineData("var memberships = database.Set<LibraryMembership>(); var filtered = memberships.Where(value => value.Role == LibraryRole.Viewer); filtered.ExecuteDeleteAsync();")]
    [InlineData("var memberships = database.Set<LibraryMembership>(); EntityFrameworkQueryableExtensions.ExecuteDeleteAsync(memberships);")]
    public void Policy_WhenAliasedBulkMembershipMutationBypassesWriter_ReportsViolation(
        string statement)
    {
        SourceFile source = MembershipFeature(statement);

        IReadOnlyList<ArchitectureViolation> violations =
            CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(
            violations,
            violation => violation.RuleId == RuleIds.LibraryMembershipMutationBoundary);
    }

    [Theory]
    [InlineData("var alias = membership; database.Remove(alias);")]
    [InlineData("LibraryMembership alias = membership; var secondAlias = alias; database.Update(secondAlias);")]
    public void Policy_WhenAliasedDirectMembershipMutationBypassesWriter_ReportsViolation(
        string statement)
    {
        SourceFile source = MembershipFeature(statement);

        IReadOnlyList<ArchitectureViolation> violations =
            CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(
            violations,
            violation => violation.RuleId == RuleIds.LibraryMembershipMutationBoundary);
    }

    [Theory]
    [InlineData("var holder = new[] { membership }; database.Remove(holder[0]);")]
    [InlineData("T Identity<T>(T value) => value; database.Remove(Identity(membership));")]
    [InlineData("var holder = new List<LibraryMembership> { membership }; database.Update(holder.Single());")]
    public void Policy_WhenMembershipFlowsThroughTypedExpressions_ReportsViolation(
        string statement)
    {
        SourceFile source = MembershipFeature(statement);

        IReadOnlyList<ArchitectureViolation> violations =
            CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(
            violations,
            violation => violation.RuleId == RuleIds.LibraryMembershipMutationBoundary);
    }

    [Theory]
    [InlineData("database.Remove((object)membership);")]
    [InlineData("object boxed = membership; database.Update(boxed);")]
    [InlineData("object Box(object value) => value; database.Remove(Box(membership));")]
    [InlineData("object boxed = true ? membership : new object(); database.Remove(boxed);")]
    public void Policy_WhenMembershipIsBoxed_ReportsViolation(string statement)
    {
        SourceFile source = MembershipFeature(statement);

        IReadOnlyList<ArchitectureViolation> violations =
            CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(
            violations,
            violation => violation.RuleId == RuleIds.LibraryMembershipMutationBoundary);
    }

    [Theory]
    [InlineData("Func<LibraryRole, bool> mutate = membership.ChangeRole; mutate(LibraryRole.Admin);")]
    [InlineData("Func<LibraryRole, bool> mutate = membership.ChangeRole; var alias = mutate; alias(LibraryRole.Admin);")]
    public void Policy_WhenMembershipMutatorMethodGroupIsInvoked_ReportsViolation(
        string statement)
    {
        SourceFile source = MembershipFeature(statement);

        IReadOnlyList<ArchitectureViolation> violations =
            CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(
            violations,
            violation => violation.RuleId == RuleIds.LibraryMembershipMutationBoundary);
    }

    [Theory]
    [InlineData("IQueryable<LibraryMembership> GetMembershipQuery(dynamic context) => context.Set<LibraryMembership>(); GetMembershipQuery(database).ExecuteDeleteAsync();")]
    [InlineData("IQueryable<LibraryMembership> GetMembershipQuery(dynamic context) => context.Set<LibraryMembership>(); var query = GetMembershipQuery(database).Where(value => value.AccountId != Guid.Empty); query.ExecuteUpdateAsync(setters => setters.SetProperty(value => value.Role, LibraryRole.Viewer));")]
    public void Policy_WhenMembershipQueryComesFromHelper_ReportsViolation(string statement)
    {
        SourceFile source = MembershipFeature(statement);

        IReadOnlyList<ArchitectureViolation> violations =
            CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(
            violations,
            violation => violation.RuleId == RuleIds.LibraryMembershipMutationBoundary);
    }

    [Theory]
    [InlineData("database.Attach(membership).State = EntityState.Deleted;")]
    [InlineData("database.Entry(membership).Property(\"Role\").CurrentValue = LibraryRole.Viewer;")]
    [InlineData("var entry = database.Entry(membership); entry.State = EntityState.Modified;")]
    [InlineData("database.Entry(membership).CurrentValues.SetValues(new { Role = LibraryRole.Admin });")]
    [InlineData("var values = database.Entry(membership).CurrentValues; values.SetValues(new { Role = LibraryRole.Admin });")]
    public void Policy_WhenChangeTrackerMutationBypassesWriter_ReportsViolation(string statement)
    {
        SourceFile source = MembershipFeature(statement);

        IReadOnlyList<ArchitectureViolation> violations =
            CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(
            violations,
            violation => violation.RuleId == RuleIds.LibraryMembershipMutationBoundary);
    }

    [Theory]
    [InlineData("var command = database.Database.GetDbConnection().CreateCommand(); command.CommandText = \"DELETE FROM libraries.library_memberships\"; command.ExecuteNonQuery();")]
    [InlineData("var command = database.Database.GetDbConnection().CreateCommand(); const string Table = \"library_memberships\"; command.CommandText = \"TRUNCATE libraries.\" + Table; command.ExecuteNonQueryAsync();")]
    public void Policy_WhenProviderAgnosticCommandMutatesMembership_ReportsViolation(
        string statement)
    {
        SourceFile source = MembershipFeature(statement);

        IReadOnlyList<ArchitectureViolation> violations =
            CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(
            violations,
            violation => violation.RuleId == RuleIds.LibraryMembershipMutationBoundary);
    }

    [Theory]
    [InlineData("database.Set<LibraryMembership>().FromSqlRaw(\"DELETE FROM libraries.library_memberships RETURNING *\").ToList();")]
    [InlineData("var query = database.Set<LibraryMembership>(); query.FromSqlInterpolated($\"UPDATE libraries.library_memberships SET role = {LibraryRole.Admin} RETURNING *\").ToList();")]
    public void Policy_WhenRawMembershipQueryContainsDml_ReportsViolation(string statement)
    {
        SourceFile source = MembershipFeature(statement);

        IReadOnlyList<ArchitectureViolation> violations =
            CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(
            violations,
            violation => violation.RuleId == RuleIds.LibraryMembershipMutationBoundary);
    }

    [Theory]
    [InlineData("database.Database.ExecuteSqlRaw(\"DELETE FROM libraries.library_memberships\");")]
    [InlineData("var command = new NpgsqlCommand(\"UPDATE libraries.library_memberships SET role = 'Viewer'\"); command.ExecuteNonQuery();")]
    [InlineData("var sql = \"INSERT INTO \" + \"libraries.library_memberships\"; database.Database.ExecuteSqlRaw(sql);")]
    public void Policy_WhenRawMembershipDmlBypassesWriter_ReportsViolation(string statement)
    {
        SourceFile source = MembershipFeature(statement);

        IReadOnlyList<ArchitectureViolation> violations =
            CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(
            violations,
            violation => violation.RuleId == RuleIds.LibraryMembershipMutationBoundary);
    }

    [Fact]
    public void Policy_WhenInterpolatedRawMembershipDmlBypassesWriter_ReportsViolation()
    {
        SourceFile source = MembershipFeature(
            """
            const string MembershipTable = "libraries.library_memberships";
            string sql = $"DELETE FROM {MembershipTable}";
            database.Database.ExecuteSqlRawAsync(sql);
            """);

        IReadOnlyList<ArchitectureViolation> violations =
            CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(
            violations,
            violation => violation.RuleId == RuleIds.LibraryMembershipMutationBoundary);
    }

    [Theory]
    [InlineData("const string Schema = \"libraries.\"; const string Table = \"library_memberships\"; var sql = \"DELETE FROM \" + Schema + Table; database.Database.ExecuteSqlRaw(sql);")]
    [InlineData("database.Database.ExecuteSqlRaw(\"TRUNCATE TABLE libraries.library_memberships\");")]
    [InlineData("var schema = \"libraries\"; var table = \"library_memberships\"; var sql = $\"UPDATE \\\"{schema}\\\".\\\"{table}\\\" SET role = 'Viewer'\"; database.Database.ExecuteSqlRaw(sql);")]
    [InlineData("var sql = \"WITH removed AS (DELETE FROM libraries.library_memberships RETURNING *) SELECT 1\"; database.Database.ExecuteSqlRaw(sql);")]
    [InlineData("var sql = \"DELETE FROM library_memberships\"; database.Database.ExecuteSqlRaw(sql);")]
    [InlineData("var schema = GetSchema(); var sql = $\"DELETE FROM {schema}.library_memberships\"; database.Database.ExecuteSqlRaw(sql);")]
    public void Policy_WhenComposedRawMembershipDmlBypassesWriter_ReportsViolation(
        string statement)
    {
        SourceFile source = MembershipFeature(statement);

        IReadOnlyList<ArchitectureViolation> violations =
            CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(
            violations,
            violation => violation.RuleId == RuleIds.LibraryMembershipMutationBoundary);
    }

    [Fact]
    public void Policy_WhenOtherEntityIsMutated_AllowsMutation()
    {
        SourceFile source = SourceFile.CSharp(
            FeaturePath,
            """
            namespace Legivum.Modules.Libraries.Features.Members;
            internal sealed class Copy { }
            internal sealed class BypassService
            {
                internal void Execute(dynamic database, Copy copy)
                {
                    database.Add(copy);
                    database.Entry(copy).State = 1;
                    database.Entry(copy).CurrentValues.SetValues(new { Value = 1 });
                    object boxed = copy;
                    database.Update(boxed);
                }
            }
            """);

        IReadOnlyList<ArchitectureViolation> violations =
            CSharpArchitecturePolicy.Evaluate([source]);

        Assert.DoesNotContain(
            violations,
            violation => violation.RuleId == RuleIds.LibraryMembershipMutationBoundary);
    }

    [Fact]
    public void Policy_WhenMembershipIsOnlyInputToNonIdentityHelper_AllowsResultMutation()
    {
        SourceFile source = MembershipFeature(
            """
            object Describe(LibraryMembership value) => new object();
            database.Add(Describe(membership));
            """);

        IReadOnlyList<ArchitectureViolation> violations =
            CSharpArchitecturePolicy.Evaluate([source]);

        Assert.DoesNotContain(
            violations,
            violation => violation.RuleId == RuleIds.LibraryMembershipMutationBoundary);
    }

    [Fact]
    public void Policy_WhenCommandMutatesAnotherTable_AllowsCommand()
    {
        SourceFile source = MembershipFeature(
            """
            var command = database.Database.GetDbConnection().CreateCommand();
            command.CommandText = "DELETE FROM libraries.library_change_journal";
            command.ExecuteNonQuery();
            """);

        IReadOnlyList<ArchitectureViolation> violations =
            CSharpArchitecturePolicy.Evaluate([source]);

        Assert.DoesNotContain(
            violations,
            violation => violation.RuleId == RuleIds.LibraryMembershipMutationBoundary);
    }

    [Fact]
    public void Policy_WhenRawSqlCannotBeProvenSafe_FailsClosed()
    {
        SourceFile source = SourceFile.CSharp(
            FeaturePath,
            """
            namespace Legivum.Modules.Libraries.Features.Members;
            internal sealed class BypassService
            {
                internal void Execute(dynamic database, string sql) =>
                    database.Database.ExecuteSqlRaw(sql);
            }
            """);

        IReadOnlyList<ArchitectureViolation> violations =
            CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(
            violations,
            violation => violation.RuleId == RuleIds.LibraryMembershipMutationBoundary);
    }

    [Fact]
    public void Policy_WhenApprovedWriterMutatesMembership_AllowsMutation()
    {
        SourceFile source = SourceFile.CSharp(
            "src/Modules/Libraries/Features/Sync/LibrarySyncMutationWriter.cs",
            """
            namespace Legivum.Modules.Libraries.Features.Sync;
            internal sealed class LibrarySyncMutationWriter
            {
                internal void Execute(dynamic database, LibraryMembership membership) =>
                    database.Remove(membership);
            }
            """);

        IReadOnlyList<ArchitectureViolation> violations =
            CSharpArchitecturePolicy.Evaluate([source]);

        Assert.DoesNotContain(
            violations,
            violation => violation.RuleId == RuleIds.LibraryMembershipMutationBoundary);
    }

    [Fact]
    public void Policy_WhenLookalikeWriterPathMutatesMembership_ReportsViolation()
    {
        SourceFile source = SourceFile.CSharp(
            "src/Modules/Libraries/Features/Sync/Nested/LibrarySyncMutationWriter.cs",
            """
            namespace Legivum.Modules.Libraries.Features.Sync.Nested;
            internal sealed class LibrarySyncMutationWriter
            {
                internal void Execute(dynamic database, LibraryMembership membership) =>
                    database.Remove(membership);
            }
            """);

        IReadOnlyList<ArchitectureViolation> violations =
            CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(
            violations,
            violation => violation.RuleId == RuleIds.LibraryMembershipMutationBoundary);
    }

    [Fact]
    public void Policy_WhenAnotherModuleMutatesMembershipTable_ReportsViolation()
    {
        SourceFile source = SourceFile.CSharp(
            "src/Modules/Sync/Features/BypassService.cs",
            """
            namespace Legivum.Modules.Sync.Features;
            internal sealed class BypassService
            {
                internal Task Execute(dynamic database) => database.Database.ExecuteSqlRawAsync(
                    "DELETE FROM libraries.library_memberships");
            }
            """);

        IReadOnlyList<ArchitectureViolation> violations =
            CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(
            violations,
            violation => violation.RuleId == RuleIds.LibraryMembershipMutationBoundary);
    }

    [Fact]
    public void Policy_WhenMembershipIsLockedForUpdate_AllowsReadOnlyQuery()
    {
        SourceFile source = MembershipFeature(
            """
            _ = database.Set<LibraryMembership>().FromSqlRaw(
                "SELECT * FROM libraries.library_memberships FOR UPDATE");
            """);

        IReadOnlyList<ArchitectureViolation> violations =
            CSharpArchitecturePolicy.Evaluate([source]);

        Assert.DoesNotContain(
            violations,
            violation => violation.RuleId == RuleIds.LibraryMembershipMutationBoundary);
    }

    [Fact]
    public void Repository_WhenMembershipWritersAreInventoried_HasNoBypass()
    {
        string repositoryRoot = RepositoryRoot.Find();

        IReadOnlyList<ArchitectureViolation> violations =
            ArchitecturePolicy.Evaluate(repositoryRoot);

        Assert.DoesNotContain(
            violations,
            violation => violation.RuleId == RuleIds.LibraryMembershipMutationBoundary);
    }

    private static SourceFile MembershipFeature(string statement) =>
        SourceFile.CSharp(
            FeaturePath,
            $$"""
            using Legivum.Modules.Libraries.Domain;
            using Microsoft.EntityFrameworkCore;
            namespace Legivum.Modules.Libraries.Features.Members;
            internal sealed class BypassService
            {
                internal void Execute(dynamic database, LibraryMembership membership)
                {
                    {{statement}}
                }
            }
            """);
}
