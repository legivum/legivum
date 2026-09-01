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
