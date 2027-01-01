using Legivum.Modules.IdentityAccess.Contracts;
using Xunit;

namespace Legivum.Api.IntegrationTests;

// The catalogue is a public contract: names may be added, never changed.
public sealed class AccessPermissionTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public void Catalogue_KeepsEveryNameItEverHad()
    {
        Assert.Equal(
            [
                "books:read",
                "books:write",
                "categories:read",
                "categories:write",
                "locations:read",
                "locations:write",
                "reading:read",
                "reading:write",
                "sessions:write",
                "lists:read",
                "lists:write",
                "goals:read",
                "goals:write",
                "notes:read",
                "reading-notes:read",
                "reading-notes:write",
            ],
            AccessPermissions.All);
        Assert.Equal(
            ["places", "notes"],
            AccessPermissions.Areas.Where(area => area.IsSensitive).Select(area => area.Name));
        Assert.Equal(
            ["timer"],
            AccessPermissions.Areas.Where(area => area.See.Count == 0).Select(area => area.Name));
    }

    [Theory]
    [Trait("Category", "Integration")]
    [InlineData(true, "books:read")]
    [InlineData(true, "goals:read")]
    [InlineData(true, "reading-notes:read")]
    [InlineData(true, "lists:read lists:write")]
    [InlineData(true, "categories:write categories:read books:read")]
    // Every choice that an older app could offer still works.
    [InlineData(true, "books:read reading:read lists:read locations:read notes:read lists:write")]
    [InlineData(true, "reading:read locations:read")]
    [InlineData(true, "books:read books:write")]
    [InlineData(true, "books:read locations:read locations:write")]
    // What a bookmark needs.
    [InlineData(true, "reading:read sessions:write")]
    [InlineData(true, "goals:read goals:write")]
    [InlineData(false, "sessions:write")]
    [InlineData(false, "reading:write books:read")]
    [InlineData(false, "locations:read locations:write")]
    [InlineData(false, "notes:read reading-notes:write")]
    [InlineData(false, "")]
    [InlineData(false, "notes:read")]
    [InlineData(false, "locations:read")]
    [InlineData(false, "lists:write books:read")]
    [InlineData(false, "categories:read")]
    [InlineData(false, "categories:read reading:read")]
    [InlineData(false, "categories:write books:read")]
    [InlineData(false, "books:write")]
    [InlineData(false, "books:read *")]
    public void Choice_NeedsWhatItCannotDoWithout(bool accepted, string names)
    {
        string[] requested = names.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(accepted, AccessPermissions.TryNormalize(requested, out IReadOnlyList<string> permissions));
        if (accepted)
        {
            Assert.Equal(AccessPermissions.All.Where(requested.Contains), permissions);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Offer_HoldsOnlyWhatWasAskedForAndWouldOpenSomething()
    {
        IReadOnlyList<PermissionArea> offered = AccessPermissions.Offer(
            ["books:read", "categories:read", "notes:read", "lists:write"]);
        Assert.Equal(["books", "categories", "notes"], offered.Select(area => area.Name));
        Assert.Empty(offered[1].Change);
        Assert.Equal(["notes:read"], offered[2].See);
        // The timer has nothing of its own to see; it comes with the readings.
        Assert.Equal(
            ["readings", "timer"],
            AccessPermissions.Offer(["reading:read", "sessions:write"]).Select(area => area.Name));
        Assert.Empty(AccessPermissions.Offer(["sessions:write"]));
        Assert.Equal(["goal"], AccessPermissions.Offer(["categories:read", "goals:read"]).Select(area => area.Name));
    }
}
