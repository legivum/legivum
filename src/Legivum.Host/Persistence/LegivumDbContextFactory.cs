using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Catalog = Legivum.Modules.Catalog;
using Libraries = Legivum.Modules.Libraries;

namespace Legivum.Host.Persistence;

public sealed class LegivumDbContextFactory
    : IDesignTimeDbContextFactory<LegivumDbContext>
{
    public LegivumDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<LegivumDbContext>();
        PersistenceOptions.Configure(
            options,
            "Host=localhost;Database=legivum");

        return new LegivumDbContext(
            options.Options,
            [
                ModuleRegistration.CreateModelConfiguration(),
                Catalog.ModuleRegistration.CreateModelConfiguration(),
                Libraries.ModuleRegistration.CreateModelConfiguration(),
            ]);
    }
}
