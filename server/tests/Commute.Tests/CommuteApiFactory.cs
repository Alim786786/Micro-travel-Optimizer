using Commute.Infrastructure;
using Commute.Infrastructure.Gtfs;
using Commute.Infrastructure.Transit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Commute.Tests;

/// <summary>
/// Hosts the API in memory. By default its database is unreachable and migrations are skipped. It never reaches the
/// internet: <paramref name="internet"/> answers instead, and without one every request fails.
/// </summary>
/// <param name="clock">The real time by default.</param>
internal sealed class CommuteApiFactory(string? connectionString = null, FakeInternet? internet = null, TimeProvider? clock = null)
    : WebApplicationFactory<Program>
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
        builder.UseSetting("Realtime:RefreshInterval", "00:00:00.1");

        var handler = internet ?? new FakeInternet(_ => throw new HttpRequestException("There is no internet in tests."));
        builder.UseSetting("Nominatim:MinInterval", handler.MinInterval.ToString());
        builder.UseSetting("ORS_API_KEY", "");
        builder.ConfigureTestServices(services =>
        {
            services.ConfigureHttpClientDefaults(http => http.ConfigurePrimaryHttpMessageHandler(() => handler));
            services.AddSingleton(clock ?? TimeProvider.System);
        });
    }

    /// <summary>Imports the tiny feed like the worker does, without telling the API, and waits until it has noticed.</summary>
    /// <param name="changes"><inheritdoc cref="TinyFeed.Create" path="/param[@name='changes']"/></param>
    public async Task ImportAndWaitAsync(CancellationToken cancellationToken, params (string FileName, string? Content)[] changes)
    {
        var timetables = Services.GetRequiredService<TimetableProvider>();
        var before = timetables.Router;
        using var feed = TinyFeed.Create(changes);
        using var file = await feed.OpenAsync(cancellationToken);
        var importer = new GtfsImporter(
            Services.GetRequiredService<NpgsqlDataSource>(), TimeProvider.System, NullLogger<GtfsImporter>.Instance);
        await importer.ImportAsync(file, force: false, cancellationToken);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        while (timetables.Router == before)
        {
            await Task.Delay(50, timeout.Token);
        }
    }
}
