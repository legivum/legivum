using Legivum.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Reading.Infrastructure;

internal sealed class ReadingModelConfiguration : ILegivumModelConfiguration
{
    public int Order => 400;

    public void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfiguration(new ReadingRecordConfiguration());
        modelBuilder.ApplyConfiguration(new ReadingAttemptConfiguration());
        modelBuilder.ApplyConfiguration(new ProgressObservationConfiguration());
        modelBuilder.ApplyConfiguration(new ReadingSessionConfiguration());
        modelBuilder.ApplyConfiguration(new WorkRatingConfiguration());
        modelBuilder.ApplyConfiguration(new ReadingNoteConfiguration());
    }
}
