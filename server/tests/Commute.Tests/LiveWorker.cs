using System.Globalization;
using Commute.Infrastructure;
using Commute.Infrastructure.Realtime;
using Commute.Infrastructure.Transit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Commute.Tests;

/// <summary>The part of the worker that reads the live feeds, with made-up answers and without waiting between them.</summary>
internal static class LiveWorker
{
    public static IHost Start(string database, TimeProvider clock, FakeInternet internet)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{DatabaseExtensions.ConnectionName}"] = database,
            ["Transit:FeedCheckInterval"] = "00:00:00.1",
            ["Realtime:PollInterval"] = "00:00:00.1",
            ["Realtime:MaintenanceInterval"] = "00:00:00.1",
            ["Realtime:AlertsPollInterval"] = "00:00:00.1",
            ["Realtime:AlertsUrl"] = "https://alerts.test/",
            ["Realtime:Feeds:Surface"] = "https://surface.test/trips",
            ["Realtime:Feeds:Subway"] = "https://subway.test/trips",
            ["Realtime:VehiclesUrl"] = "https://vehicles.test/",
        });
        builder.AddServiceDefaults();
        builder.AddCommuteDatabase();
        builder.Services.AddSingleton(clock);
        builder.AddTransitRouting();
        builder.AddLiveFeedPolling();
        builder.Services.ConfigureHttpClientDefaults(http => http.ConfigurePrimaryHttpMessageHandler(() => internet));
        var host = builder.Build();
        host.Start();
        return host;
    }

    public static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        while (!await condition())
        {
            await Task.Delay(50, timeout.Token);
        }
    }
}

/// <summary>Starts at a time on Wednesday 2026-12-09. Timers run at normal speed.</summary>
internal sealed class TestClock(string time) : TimeProvider
{
    private long _ticks = At(time).UtcTicks;

    public static DateTimeOffset At(string time) =>
        new(DateTime.Parse($"2026-12-09T{time}", CultureInfo.InvariantCulture), TimeSpan.FromHours(-5));

    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);

    public void Advance(TimeSpan time) => Interlocked.Add(ref _ticks, time.Ticks);
}
