using Microsoft.EntityFrameworkCore;

namespace Commute.Infrastructure.Persistence;

public sealed class CommuteDbContext(DbContextOptions<CommuteDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("postgis");
    }
}
