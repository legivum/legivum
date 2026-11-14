using Legivum.Modules.Libraries.Contracts;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed partial class LibraryPullProjectionIntegrationTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task DeterministicInterleavedMutationSequences_ConvergeAfterQuiescence()
    {
        Guid account = await SeedAccountAsync();
        Guid[] libraries = [await SeedLibraryAsync(account), await SeedLibraryAsync(account), await SeedLibraryAsync(account)];
        var expected = libraries.ToDictionary(id => id, _ => "Editor");
        var applied = new Dictionary<Guid, string>();
        var random = new Random(84117);
        LibraryPullPosition? position = null;
        for (int step = 0; step < 60; step++)
        {
            Guid library = libraries[random.Next(libraries.Length)];
            int mutation = random.Next(3);
            if (mutation == 0)
            {
                await ExecuteSqlAsync("DELETE FROM libraries.library_memberships WHERE account_id=@account AND library_id=@library",
                    ("account", account), ("library", library));
                expected.Remove(library);
            }
            else
            {
                string role = mutation == 1 ? "Viewer" : "Editor";
                await ExecuteSqlAsync("""
                    INSERT INTO libraries.library_memberships(account_id,library_id,role,joined_at)
                    VALUES(@account,@library,@role,now())
                    ON CONFLICT(library_id,account_id) DO UPDATE SET role=excluded.role
                    """, ("account", account), ("library", library), ("role", role));
                expected[library] = role;
            }
            if (random.Next(2) == 0)
            {
                LibraryPullPage page = await ReadAsync(account, position, random.Next(1, 3));
                Apply(page);
                position = page.NextPosition;
            }
        }
        bool caughtUp = false;
        for (int pageNumber = 0; pageNumber < 20 && !caughtUp; pageNumber++)
        {
            LibraryPullPage page = await ReadAsync(account, position, 1);
            Apply(page);
            position = page.NextPosition;
            caughtUp = page.IsCaughtUp;
        }
        Assert.True(caughtUp);
        Assert.Equal(expected.OrderBy(pair => pair.Key), applied.OrderBy(pair => pair.Key));

        void Apply(LibraryPullPage page)
        {
            Assert.False(page.IsStale);
            Assert.True(page.Items.Count <= 2);
            foreach (LibraryPullItem item in page.Items)
            {
                if (item.Library is null) applied.Remove(item.LibraryId);
                else applied[item.LibraryId] = item.Library.Role;
            }
        }
    }
}
