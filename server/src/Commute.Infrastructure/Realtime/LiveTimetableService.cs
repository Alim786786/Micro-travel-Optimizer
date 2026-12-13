using Commute.Core.Transit;
using Commute.Core.Transit.Live;
using Commute.Infrastructure.Transit;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Commute.Infrastructure.Realtime;

/// <param name="IsInUse">Whether plans use it right now. Not when it is too old or for another timetable.</param>
public sealed record FeedStatus(SnapshotInfo Snapshot, TimeSpan Age, bool IsInUse);

/// <summary>
/// Keeps the delays of the loaded timetable current: reads what the worker stored, and drops what is too old. Plans
/// then use the published times, also when the worker or the database is down.
/// </summary>
public sealed class LiveTimetableService(
    LiveSnapshotStore store,
    TimetableProvider timetables,
    IOptions<RealtimeOptions> options,
    TimeProvider timeProvider,
    ILogger<LiveTimetableService> logger) : BackgroundService
{
    /// <summary>Clocks differ a little, but a feed from the future is a mistake.</summary>
    private static readonly TimeSpan MaxClockDifference = TimeSpan.FromMinutes(1);

    /// <summary>Old data must also be dropped while the database doesn't answer.</summary>
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(5);

    private volatile IReadOnlyDictionary<LiveFeed, Snapshot> _snapshots = new Dictionary<LiveFeed, Snapshot>();
    private bool _canRead = true;

    private sealed record Snapshot(SnapshotInfo Info, IReadOnlyList<TripDelay> Trips);

    // What the current live timetable was made of
    private RaptorRouter? _builtFor;
    private LiveTimetable? _built;
    private (DateOnly Today, string Snapshots) _builtFrom;

    /// <summary>The last snapshot of each feed that the API knows.</summary>
    public IReadOnlyList<FeedStatus> GetStatus()
    {
        var loaded = timetables.Current;
        return
        [
            .. _snapshots.Values.OrderBy(snapshot => snapshot.Info.Feed).Select(snapshot => new FeedStatus(
                snapshot.Info,
                timeProvider.GetUtcNow() - snapshot.Info.Timestamp,
                loaded?.Live?.Feeds.Contains(snapshot.Info.Feed) ?? false)),
        ];
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.RefreshInterval, timeProvider);
        do
        {
            await ReadAsync(stoppingToken);
            try
            {
                Refresh();
            }
            catch (Exception exception)
            {
                // Rather no live data than old data that looks current
                logger.LogError(exception, "Could not apply the live predictions, so plans use the published times");
                _snapshots = new Dictionary<LiveFeed, Snapshot>();
                if (timetables.Current is { Live: not null } current)
                {
                    timetables.TryUpdate(current, current with { Live = null });
                }
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task ReadAsync(CancellationToken cancellationToken)
    {
        var known = _snapshots;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ReadTimeout);
        try
        {
            var stored = await store.ReadAsync(info => Find(info) is not null, timeout.Token);
            if (stored.Count != known.Count || stored.Any(snapshot => snapshot.Trips is not null))
            {
                _snapshots = stored.ToDictionary(
                    snapshot => snapshot.Info.Feed,
                    snapshot => snapshot.Trips is null ? Find(snapshot.Info)! : new Snapshot(snapshot.Info, snapshot.Trips));
            }

            _canRead = true;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            if (_canRead)
            {
                logger.LogWarning("Could not read live predictions, and will keep trying: {Error}", exception.Message);
            }

            _canRead = false;
        }

        Snapshot? Find(SnapshotInfo info) =>
            known.TryGetValue(info.Feed, out var snapshot)
            && (snapshot.Info.Timestamp, snapshot.Info.GtfsFeedId) == (info.Timestamp, info.GtfsFeedId) ? snapshot : null;
    }

    private void Refresh()
    {
        if (timetables.Current is not { } loaded)
        {
            return;
        }

        var now = timeProvider.GetUtcNow();
        var usable = _snapshots.Values
            .Where(snapshot => snapshot.Info.GtfsFeedId == loaded.FeedId
                && now - snapshot.Info.Timestamp <= options.Value.MaxAge
                && now - snapshot.Info.Timestamp >= -MaxClockDifference)
            .ToList();

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, loaded.Router.Timetable.TimeZone).DateTime);
        var from = (today, string.Join(' ', usable.Select(snapshot => $"{snapshot.Info.Feed}@{snapshot.Info.Timestamp:O}").Order()));
        if (ReferenceEquals(loaded.Router, _builtFor) && ReferenceEquals(loaded.Live, _built) && from == _builtFrom)
        {
            return;
        }

        var feeds = usable.Select(snapshot => snapshot.Info.Feed).ToHashSet();
        var live = feeds.Count == 0 ? null : LiveTimetable.Create(loaded.Router, [.. usable.SelectMany(snapshot => snapshot.Trips)], feeds, today);
        LogChange(loaded.Live?.Feeds, feeds);

        // Fails if something else changed in the meantime, such as the timetable. The next refresh is then for that one
        if (timetables.TryUpdate(loaded, loaded with { Live = live }))
        {
            (_builtFor, _built, _builtFrom) = (loaded.Router, live, from);
        }
    }

    private void LogChange(IReadOnlySet<LiveFeed>? before, HashSet<LiveFeed> after)
    {
        foreach (var feed in Enum.GetValues<LiveFeed>())
        {
            var (was, isNow) = (before?.Contains(feed) ?? false, after.Contains(feed));
            if (was != isNow)
            {
                logger.LogInformation("Plans now use {Source} for the {Feed}", isNow ? "live predictions" : "published times only", feed);
            }
        }
    }
}
