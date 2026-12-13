using Commute.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Commute.Tests;

/// <summary>
/// Hosts the API in memory. By default its database is unreachable and migrations are skipped. It never reaches the
/// internet: <paramref name="internet"/> answers instead, and without one every request fails.
/// </summary>
internal sealed class CommuteApiFactory(string? connectionString = null, FakeInternet? internet = null) : WebApplicationFactory<Program>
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

        var handler = internet ?? new FakeInternet(_ => throw new HttpRequestException("There is no internet in tests."));
        builder.UseSetting("Nominatim:MinInterval", handler.MinInterval.ToString());
        builder.UseSetting("ORS_API_KEY", "");
        builder.ConfigureTestServices(services =>
            services.ConfigureHttpClientDefaults(http => http.ConfigurePrimaryHttpMessageHandler(() => handler)));
    }
}
