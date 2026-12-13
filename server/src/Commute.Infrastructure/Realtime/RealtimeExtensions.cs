using Commute.Core.Transit.Live;
using Commute.Infrastructure.Planning;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace Commute.Infrastructure.Realtime;

public static class RealtimeExtensions
{
    /// <summary>A snapshot is under 1 MB.</summary>
    private const int MaxFeedBytes = 20_000_000;

    /// <summary>
    /// Reads the live feeds and stores what they say. For the worker. Needs <see cref="DatabaseExtensions.AddCommuteDatabase"/>
    /// and <see cref="Transit.TransitExtensions.AddTransitRouting"/>.
    /// </summary>
    public static TBuilder AddLiveFeedPolling<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.AddRealtimeStore();
        builder.Services.AddSingleton<RealtimeMetrics>();
        builder.Services.AddSingleton<VehicleStore>();
        builder.Services.AddSingleton<ILiveFeedReader, VehicleFeedReader>();
        builder.Services.AddSingleton<ILiveFeedReader, AlertFeedReader>();
        foreach (var feed in Enum.GetValues<LiveFeed>())
        {
            builder.Services.AddSingleton<ILiveFeedReader>(services => ActivatorUtilities.CreateInstance<TripFeedReader>(services, feed));
        }

        foreach (var feed in (string[])[.. Enum.GetNames<LiveFeed>(), VehicleFeedReader.FeedName, AlertFeedReader.FeedName])
        {
            // One client each, because a client's circuit breaker stops all of its requests
            builder.Services.AddHttpClient(LiveFeedPoller.GetClientName(feed), client =>
                {
                    client.MaxResponseContentBufferSize = MaxFeedBytes;
                    client.DefaultRequestHeaders.UserAgent.ParseAdd(PlanningExtensions.UserAgentProduct);
                })
                .ReplaceResilience();
        }

        builder.Services.AddHostedService<LiveFeedPoller>();
        builder.Services.AddSingleton<DelayHistoryStore>();
        builder.Services.AddHostedService<RealtimeMaintenance>();
        return builder;
    }

    /// <summary>
    /// Applies the stored delays and alerts to the loaded timetable. For the API. Needs
    /// <see cref="DatabaseExtensions.AddCommuteDatabase"/> and <see cref="Transit.TransitExtensions.AddTransitRouting"/>.
    /// </summary>
    public static TBuilder AddLiveTimes<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.AddRealtimeStore();
        builder.Services.AddSingleton<LiveTimetableService>();
        builder.Services.AddHostedService(services => services.GetRequiredService<LiveTimetableService>());
        builder.Services.AddSingleton<ServiceAlertService>();
        builder.Services.AddHostedService(services => services.GetRequiredService<ServiceAlertService>());
        return builder;
    }

    private static void AddRealtimeStore<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.Services.AddOptions<RealtimeOptions>().BindConfiguration(RealtimeOptions.SectionName);
        builder.Services.AddSingleton<LiveSnapshotStore>();
        builder.Services.AddSingleton<AlertStore>();
    }

    /// <summary>
    /// The circuit breaker that ServiceDefaults gives every client waits for 100 requests in 30 s, and a feed gets 3 a
    /// minute. The next poll is a better retry than waiting long for this one.
    /// </summary>
    private static void ReplaceResilience(this IHttpClientBuilder client)
    {
        client.ConfigureAdditionalHttpMessageHandlers((handlers, _) =>
        {
            foreach (var handler in handlers.OfType<ResilienceHandler>().ToList())
            {
                handlers.Remove(handler);
            }
        });

        client.AddResilienceHandler("live-feed", pipeline => pipeline
            .AddTimeout(TimeSpan.FromSeconds(18))
            .AddRetry(new HttpRetryStrategyOptions { MaxRetryAttempts = 2, Delay = TimeSpan.FromSeconds(1), BackoffType = DelayBackoffType.Exponential, UseJitter = true })
            .AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
            {
                SamplingDuration = TimeSpan.FromMinutes(2),
                MinimumThroughput = 6,
                FailureRatio = 0.8,
                BreakDuration = TimeSpan.FromMinutes(1),
            })
            .AddTimeout(TimeSpan.FromSeconds(8)));
    }
}
