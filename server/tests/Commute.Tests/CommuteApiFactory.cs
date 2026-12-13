using Commute.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Commute.Tests;

/// <summary>Hosts the API in memory. By default its database is unreachable and migrations are skipped.</summary>
internal sealed class CommuteApiFactory(string? connectionString = null) : WebApplicationFactory<Program>
{
    private const string UnreachableDatabase = "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=2";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Database:MigrateOnStartup", (connectionString is not null).ToString());
        builder.UseSetting(
            $"ConnectionStrings:{DatabaseExtensions.ConnectionName}",
            connectionString ?? UnreachableDatabase);

        // Tests shouldn't have to wait for an imported feed to be noticed
        builder.UseSetting("Transit:FeedCheckInterval", "00:00:00.1");
    }
}
