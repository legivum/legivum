using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Catalog = Legivum.Modules.Catalog;
using Intake = Legivum.Modules.Intake;
using Libraries = Legivum.Modules.Libraries;
using Media = Legivum.Modules.Media;
using Planning = Legivum.Modules.Planning;
using Reading = Legivum.Modules.Reading;
using Sync = Legivum.Modules.Sync;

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
                Reading.ModuleRegistration.CreateModelConfiguration(),
                Sync.ModuleRegistration.CreateModelConfiguration(),
                Media.ModuleRegistration.CreateModelConfiguration(),
                Planning.ModuleRegistration.CreateModelConfiguration(),
                Intake.ModuleRegistration.CreateModelConfiguration(),
            ]);
    }
}
