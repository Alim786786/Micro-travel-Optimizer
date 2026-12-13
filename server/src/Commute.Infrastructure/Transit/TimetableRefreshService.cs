using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Commute.Infrastructure.Transit;

/// <summary>
/// Loads the timetable at startup, and again whenever another feed becomes active: imports run in a separate
/// process. Nothing waits for it, so the API starts without a feed or even without a database.
/// </summary>
internal sealed class TimetableRefreshService(
    TimetableLoader loader,
    TimetableProvider provider,
    IOptions<TransitOptions> options,
    TimeProvider timeProvider,
    ILogger<TimetableRefreshService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.FeedCheckInterval, timeProvider);
        do
        {
            try
            {
                await RefreshAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(
                    exception,
                    "Could not load the timetable; trying again in {Interval}. Until then, {Fallback}.",
                    options.Value.FeedCheckInterval,
                    provider.Current is null ? "no routes can be planned" : "the previous one stays in use");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        var activeFeedId = await loader.GetActiveFeedIdAsync(cancellationToken);
        if (activeFeedId is not null && activeFeedId != provider.Current?.FeedId)
        {
            provider.Current = await loader.LoadAsync(cancellationToken) ?? provider.Current;
        }
    }
}
