using Microsoft.EntityFrameworkCore;

namespace Legivum.BuildingBlocks.Persistence;

public sealed class LegivumDbContext(
    DbContextOptions<LegivumDbContext> options) : DbContext(options);
