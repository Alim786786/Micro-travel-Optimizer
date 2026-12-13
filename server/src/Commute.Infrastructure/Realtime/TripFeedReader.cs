using Commute.Core.Transit.Live;
using Commute.Infrastructure.Transit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TransitRealtime;

namespace Commute.Infrastructure.Realtime;

/// <summary>Matches the predictions of one feed to the timetable and stores the delays for the API.</summary>
internal sealed class TripFeedReader(
    LiveFeed feed,
    TimetableProvider timetables,
    LiveSnapshotStore store,
    RealtimeMetrics metrics,
    IOptions<RealtimeOptions> options,
    ILogger<TripFeedReader> logger) : ILiveFeedReader
{
    private const double LowMatchRate = 0.5;

    // Of the snapshot stored last
    private int? _gtfsFeedId;
    private DateTimeOffset _timestamp;

    private bool _hasLowMatchRate;

    public string Name => feed.ToString();
    public string? Url => options.Value.Feeds.GetValueOrDefault(feed);
    public TimeSpan Interval => options.Value.PollInterval;
    public bool IsReady => timetables.Current is not null;

    public async Task<PollResult> StoreAsync(FeedMessage message, DateTimeOffset timestamp, CancellationToken cancellationToken)
    {
        var timetable = timetables.Current!;
        var predictions = TripUpdateReader.Read(message);
        if (predictions.Count == 0)
        {
            // It doesn't mean that nothing runs, so the last snapshot stays until it is too old
            return PollResult.Empty;
        }

        if (_gtfsFeedId == timetable.FeedId && timestamp <= _timestamp)
        {
            return PollResult.Unchanged;
        }

        var match = PredictionMatcher.Match(timetable.Router.Timetable, predictions, timestamp, options.Value.Limits);
        metrics.RecordMatch(feed, match);
        await store.SaveAsync(new SnapshotInfo(feed, timestamp, timetable.FeedId, match.Outcomes), match.Trips, cancellationToken);
        (_gtfsFeedId, _timestamp) = (timetable.FeedId, timestamp);
        LogMatch(match);
        return PollResult.Stored;
    }

    private void LogMatch(MatchedFeed match)
    {
        var isLow = match.MatchRate < LowMatchRate;
        if (isLow && !_hasLowMatchRate)
        {
            logger.LogWarning(
                "Only {Rate:P0} of the {Feed} trips are in the timetable for today. It is probably outdated: run import-gtfs.",
                match.MatchRate, feed);
        }

        _hasLowMatchRate = isLow;
        logger.LogDebug(
            "{Feed}: {Trips} trips, {Outcomes}",
            feed, match.TripCount, string.Join(", ", match.Outcomes.Select(outcome => $"{outcome.Key} {outcome.Value}")));
    }
}
