using Commute.Core.Transit.Live;
using Commute.Infrastructure.Transit;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Commute.Infrastructure.Realtime;

/// <summary>Adds the current delays to the history every 5 minutes, and removes live data that is too old.</summary>
internal sealed class RealtimeMaintenance(
    LiveSnapshotStore snapshots,
    DelayHistoryStore history,
    VehicleStore vehicles,
    TimetableProvider timetables,
    IOptions<RealtimeOptions> options,
    TimeProvider timeProvider,
    ILogger<RealtimeMaintenance> logger) : BackgroundService
{
    private static readonly TimeSpan Period = TimeSpan.FromMinutes(5);

    // Per feed, because the subway's can be empty while the surface's isn't
    private readonly Dictionary<LiveFeed, DateTimeOffset> _recorded = [];
    private bool _works = true;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // More often than the period, so that none is skipped when a timer is late or there was no data for a moment
        using var timer = new PeriodicTimer(options.Value.MaintenanceInterval, timeProvider);
        do
        {
            try
            {
                var now = timeProvider.GetUtcNow();
                await RecordAsync(now, stoppingToken);
                await history.RemoveBeforeAsync(now - options.Value.HistoryRetention, stoppingToken);
                await vehicles.RemoveBeforeAsync(now - options.Value.VehicleMaxAge, stoppingToken);
                _works = true;
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                if (_works)
                {
                    logger.LogWarning("Could not update the history of delays, and will keep trying: {Error}", exception.Message);
                }

                _works = false;
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task RecordAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (timetables.Current is not { } timetable)
        {
            return;
        }

        var period = new DateTimeOffset(now.UtcTicks - (now.UtcTicks % Period.Ticks), TimeSpan.Zero);
        foreach (var (info, trips) in await snapshots.ReadAsync(info => !IsDue(info), cancellationToken))
        {
            if (trips is not null)
            {
                await history.SaveAsync(period, RouteDelay.Summarize(timetable.Router.Timetable, trips), cancellationToken);
                _recorded[info.Feed] = period;
            }
        }

        bool IsDue(SnapshotInfo info) =>
            _recorded.GetValueOrDefault(info.Feed) != period
            && info.GtfsFeedId == timetable.FeedId
            && now - info.Timestamp <= options.Value.MaxAge;
    }
}
