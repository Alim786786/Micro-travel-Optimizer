using Commute.Core.Transit.Live;
using Commute.Infrastructure.Transit;
using Google.Protobuf;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TransitRealtime;

namespace Commute.Infrastructure.Realtime;

/// <summary>
/// Reads the TTC's live feeds again and again, matches them to the timetable and stores the result for the API. Each
/// feed has its own loop, so that trouble with one doesn't hold up the other.
/// </summary>
internal sealed class LiveFeedPoller(
    IHttpClientFactory httpClientFactory,
    TimetableProvider timetables,
    LiveSnapshotStore store,
    RealtimeMetrics metrics,
    IOptions<RealtimeOptions> options,
    TimeProvider timeProvider,
    ILogger<LiveFeedPoller> logger) : BackgroundService
{
    private const double LowMatchRate = 0.5;

    public static string GetClientName(LiveFeed feed) => $"ttc-live-{feed}";

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(options.Value.Feeds.Select(feed => PollAsync(feed.Key, feed.Value, stoppingToken)));

    private async Task PollAsync(LiveFeed feed, string url, CancellationToken cancellationToken)
    {
        var state = new FeedState();
        using var timer = new PeriodicTimer(options.Value.PollInterval, timeProvider);
        do
        {
            PollResult result;
            Exception? error = null;
            try
            {
                result = await PollOnceAsync(feed, url, state, cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                error = exception;
                result = exception is InvalidProtocolBufferException or InvalidDataException ? PollResult.Undecodable : PollResult.Failed;
            }

            metrics.RecordPoll(feed, result);
            LogChange(feed, state, result, error);
        }
        while (await timer.WaitForNextTickAsync(cancellationToken));
    }

    private async Task<PollResult> PollOnceAsync(LiveFeed feed, string url, FeedState state, CancellationToken cancellationToken)
    {
        if (timetables.Current is not { } timetable)
        {
            return PollResult.NoTimetable;
        }

        using var httpClient = httpClientFactory.CreateClient(GetClientName(feed));
        var message = FeedMessage.Parser.ParseFrom(await httpClient.GetByteArrayAsync(url, cancellationToken));
        if (message.Header is null)
        {
            // Other data can look like a valid message without any known fields
            throw new InvalidDataException("The answer has no feed header.");
        }

        var timestamp = TripUpdateReader.GetTimestamp(message);
        metrics.RecordFeed(feed, timeProvider.GetUtcNow() - timestamp, message.Entity.Count);
        var predictions = TripUpdateReader.Read(message);
        if (predictions.Count == 0)
        {
            // It doesn't mean that nothing runs, so the last snapshot stays until it is too old
            return PollResult.Empty;
        }

        if (state.GtfsFeedId == timetable.FeedId && timestamp <= state.Timestamp)
        {
            return PollResult.Unchanged;
        }

        var match = PredictionMatcher.Match(timetable.Router.Timetable, predictions, timestamp, options.Value.Limits);
        metrics.RecordMatch(feed, match);
        await store.SaveAsync(new SnapshotInfo(feed, timestamp, timetable.FeedId, match.Outcomes), match.Trips, cancellationToken);
        (state.GtfsFeedId, state.Timestamp) = (timetable.FeedId, timestamp);
        LogMatch(feed, state, match);
        return PollResult.Stored;
    }

    private void LogMatch(LiveFeed feed, FeedState state, MatchedFeed match)
    {
        var isLow = match.MatchRate < LowMatchRate;
        if (isLow && !state.HasLowMatchRate)
        {
            logger.LogWarning(
                "Only {Rate:P0} of the {Feed} trips are in the timetable for today. It is probably outdated: run import-gtfs.",
                match.MatchRate, feed);
        }

        state.HasLowMatchRate = isLow;
        logger.LogDebug(
            "{Feed}: {Trips} trips, {Outcomes}",
            feed, match.TripCount, string.Join(", ", match.Outcomes.Select(outcome => $"{outcome.Key} {outcome.Value}")));
    }

    /// <summary>Logs when a feed stops or starts working, and not the same thing three times a minute.</summary>
    private void LogChange(LiveFeed feed, FeedState state, PollResult result, Exception? error)
    {
        var works = result is PollResult.Stored or PollResult.Unchanged or PollResult.Empty;
        if (works && state.Works != true)
        {
            logger.LogInformation("Reading live {Feed} predictions every {Interval}", feed, options.Value.PollInterval);
        }
        else if (result == PollResult.NoTimetable && state.LastResult != PollResult.NoTimetable)
        {
            logger.LogInformation("Waiting for a timetable before reading live {Feed} predictions", feed);
        }
        else if (error is not null && (state.Works != false || state.LastResult == PollResult.NoTimetable))
        {
            logger.LogWarning(
                "Could not read or store live {Feed} predictions, and will keep trying every {Interval}: {Error}",
                feed, options.Value.PollInterval, error.Message);
        }

        (state.Works, state.LastResult) = (works, result);
    }

    private sealed class FeedState
    {
        /// <summary>Of the snapshot stored last.</summary>
        public int? GtfsFeedId { get; set; }
        public DateTimeOffset Timestamp { get; set; }
        public bool HasLowMatchRate { get; set; }
        public bool? Works { get; set; }
        public PollResult? LastResult { get; set; }
    }
}
