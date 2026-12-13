using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Commute.Infrastructure.Persistence;

/// <summary>
/// Lets <c>dotnet ef migrations add</c> run without the API or a database. The connection string is only
/// used by commands that connect, such as <c>dotnet ef database update --connection ...</c>.
/// </summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<CommuteDbContext>
{
    public CommuteDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<CommuteDbContext>()
            .UseNpgsql("Host=localhost;Database=commutedb", npgsql => npgsql.UseNetTopologySuite())
            .Options;

        return new CommuteDbContext(options);
    }
}
